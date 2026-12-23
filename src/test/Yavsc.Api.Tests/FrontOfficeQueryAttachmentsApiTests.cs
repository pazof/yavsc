using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Yavsc.Api.Test.Fixtures;
using Yavsc.Helpers;
using Yavsc.Models;
using Yavsc.Models.Billing;
using Yavsc.Models.Workflow;
using Yavsc.Tests.Shared;

namespace Yavsc.Api.Test;

[Trait("Category", "non-reg")]
[Collection("Yavsc Api")]
public sealed class FrontOfficeQueryAttachmentsApiTests : IClassFixture<ApiWebServerFixture>
{
    private readonly ApiWebServerFixture _fixture;

    public FrontOfficeQueryAttachmentsApiTests(ApiWebServerFixture fixture) => _fixture = fixture;

    private HttpClient NewClient(string subject = "bob", string scope = "api")
    {
        var handler = new HttpClientHandler
        {
            ServerCertificateCustomValidationCallback = (_, _, _, _) => true
        };
        var http = new HttpClient(handler) { BaseAddress = new Uri(_fixture.BaseAddress) };
        http.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestTokenIssuer.Issue(subject, scope));
        return http;
    }

    private long Seed()
    {
        WorkflowHelpers.ConfigureBillingService();
        _fixture.ResetAndSeedActivityGraph();
        using var scope = _fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var query = new RdvQuery
        {
            ActivityCode = "dev",
            ClientId = "bob",
            PerformerId = "alice",
            Consent = true,
            UserCreated = "bob",
            UserModified = "bob",
            DateCreated = DateTime.UtcNow,
            DateModified = DateTime.UtcNow,
            EventDate = DateTime.UtcNow.AddDays(1),
            Location = db.Locations.Single(location => location.Address == "1 rue du Test"),
            Reason = "Demande de devis",
            Status = QueryStatus.InProgress,
            Description = "Demande en attente",
        };
        db.RdvQueries.Add(query);
        db.SaveChanges();
        return query.Id;
    }

    private IReadOnlyList<string> AttachedPaths(long queryId)
    {
        using var scope = _fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return db.NominativeServiceCommands.Single(query => query.Id == queryId).AttachedFiles;
    }

    private static string AttachUrl(long queryId) =>
        $"/api/v1/front/query/{queryId}/attachments?billingCode=Rdv";

    private static async Task<HttpResponseMessage> DetachAsync(
        HttpClient http, long queryId, string path, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, AttachUrl(queryId))
        {
            Content = JsonContent.Create(new { path })
        };
        return await http.SendAsync(request, ct);
    }

    [Fact]
    public async Task Client_attaching_a_path_persists_it_without_a_file_row()
    {
        var queryId = Seed();
        using var http = NewClient();

        var response = await http.PostAsJsonAsync(
            AttachUrl(queryId),
            new { path = "demande-photo.jpg" },
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(["demande-photo.jpg"], AttachedPaths(queryId));
        using var scope = _fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Empty(db.UploadedFiles);
    }

    [Fact]
    public async Task Provider_cannot_attach_to_a_query()
    {
        var queryId = Seed();
        using var http = NewClient("alice");

        var response = await http.PostAsJsonAsync(
            AttachUrl(queryId),
            new { path = "demande-photo.jpg" },
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(AttachedPaths(queryId));
    }

    [Fact]
    public async Task Client_cannot_attach_a_path_that_escapes_their_root()
    {
        var queryId = Seed();
        using var http = NewClient();

        var response = await http.PostAsJsonAsync(
            AttachUrl(queryId),
            new { path = "../alice/provider.pdf" },
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(AttachedPaths(queryId));
    }

    [Fact]
    public async Task Client_detaches_a_path()
    {
        var queryId = Seed();
        using var http = NewClient();
        await http.PostAsJsonAsync(
            AttachUrl(queryId),
            new { path = "demande-photo.jpg" },
            TestContext.Current.CancellationToken);

        var response = await DetachAsync(
            http, queryId, "demande-photo.jpg", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty(AttachedPaths(queryId));
    }

    [Fact]
    public async Task Provider_cannot_detach()
    {
        var queryId = Seed();
        using var bob = NewClient();
        await bob.PostAsJsonAsync(
            AttachUrl(queryId),
            new { path = "demande-photo.jpg" },
            TestContext.Current.CancellationToken);
        using var alice = NewClient("alice");

        var response = await DetachAsync(
            alice, queryId, "demande-photo.jpg", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(["demande-photo.jpg"], AttachedPaths(queryId));
    }

    [Fact]
    public async Task Parties_can_list_path_attachments_without_file_ids()
    {
        var queryId = Seed();
        using var bob = NewClient();
        await bob.PostAsJsonAsync(
            AttachUrl(queryId),
            new { path = "demande-photo.jpg" },
            TestContext.Current.CancellationToken);

        foreach (var subject in new[] { "bob", "alice" })
        {
            using var http = NewClient(subject);
            var response = await http.GetAsync(AttachUrl(queryId), TestContext.Current.CancellationToken);
            var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var doc = JsonDocument.Parse(body);
            var item = Assert.Single(doc.RootElement.EnumerateArray());
            Assert.Equal("demande-photo.jpg", item.GetProperty("path").GetString());
            Assert.Equal("bob", item.GetProperty("ownerId").GetString());
            Assert.Equal("bob", item.GetProperty("ownerName").GetString());
            Assert.False(item.TryGetProperty("fileId", out _));
        }
    }

    [Fact]
    public async Task Third_party_cannot_list_attachments()
    {
        var queryId = Seed();
        using var carol = NewClient("carol");

        var response = await carol.GetAsync(
            AttachUrl(queryId),
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }
}
