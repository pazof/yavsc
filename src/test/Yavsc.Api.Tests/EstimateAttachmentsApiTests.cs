using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Yavsc.Api.Test.Fixtures;
using Yavsc.Models;
using Yavsc.Models.Billing;
using Yavsc.Tests.Shared;

namespace Yavsc.Api.Test;

[Trait("Category", "non-reg")]
[Collection("Yavsc Api")]
public sealed class EstimateAttachmentsApiTests : IClassFixture<ApiWebServerFixture>
{
    private readonly ApiWebServerFixture _fixture;

    public EstimateAttachmentsApiTests(ApiWebServerFixture fixture) => _fixture = fixture;

    private HttpClient NewClient(string subject = "alice", string scope = "api")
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
        _fixture.ResetAndSeedActivityGraph();
        using var scope = _fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var estimate = new Estimate
        {
            ClientId = "bob",
            OwnerId = "alice",
            CommandType = BillingCodes.Rdv,
            Title = "Devis prestation",
            Description = "Devis de test",
            AttachedFiles = [],
            AttachedGraphics = [],
            Bill =
            [
                new CommandLine
                {
                    Name = "Prestation", Description = "Prestation de base",
                    Count = 1, UnitaryCost = 120m, Currency = "EUR"
                }
            ],
        };
        db.Estimates.Add(estimate);
        db.SaveChanges();
        return estimate.Id;
    }

    private IReadOnlyList<string> AttachedPaths(long estimateId)
    {
        using var scope = _fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return db.Estimates.Single(e => e.Id == estimateId).AttachedFiles;
    }

    private static async Task<HttpResponseMessage> DeleteAsync(
        HttpClient http, long estimateId, string path, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Delete, $"/api/v1/estimate/{estimateId}/attachments")
        {
            Content = JsonContent.Create(new { path })
        };
        return await http.SendAsync(request, ct);
    }

    [Fact]
    public async Task Provider_attaching_a_path_persists_it_without_a_file_row()
    {
        var estimateId = Seed();
        using var http = NewClient();

        var response = await http.PostAsJsonAsync(
            $"/api/v1/estimate/{estimateId}/attachments",
            new { path = "provider-doc.pdf" },
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(["provider-doc.pdf"], AttachedPaths(estimateId));
        using var scope = _fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Empty(db.UploadedFiles);
    }

    [Fact]
    public async Task Attaching_the_same_path_twice_is_idempotent()
    {
        var estimateId = Seed();
        using var http = NewClient();

        await http.PostAsJsonAsync(
            $"/api/v1/estimate/{estimateId}/attachments",
            new { path = "provider-doc.pdf" },
            TestContext.Current.CancellationToken);
        var second = await http.PostAsJsonAsync(
            $"/api/v1/estimate/{estimateId}/attachments",
            new { path = "provider-doc.pdf" },
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(["provider-doc.pdf"], AttachedPaths(estimateId));
    }

    [Fact]
    public async Task Non_provider_cannot_attach_to_an_estimate()
    {
        var estimateId = Seed();
        using var http = NewClient("bob");

        var response = await http.PostAsJsonAsync(
            $"/api/v1/estimate/{estimateId}/attachments",
            new { path = "provider-doc.pdf" },
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(AttachedPaths(estimateId));
    }

    [Fact]
    public async Task Provider_cannot_attach_a_path_that_escapes_their_root()
    {
        var estimateId = Seed();
        using var http = NewClient();

        var response = await http.PostAsJsonAsync(
            $"/api/v1/estimate/{estimateId}/attachments",
            new { path = "../bob/secret.pdf" },
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(AttachedPaths(estimateId));
    }

    [Fact]
    public async Task Provider_detaches_a_path()
    {
        var estimateId = Seed();
        using var http = NewClient();
        await http.PostAsJsonAsync(
            $"/api/v1/estimate/{estimateId}/attachments",
            new { path = "provider-doc.pdf" },
            TestContext.Current.CancellationToken);

        var response = await DeleteAsync(
            http, estimateId, "provider-doc.pdf", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty(AttachedPaths(estimateId));
    }

    [Fact]
    public async Task Non_provider_cannot_detach()
    {
        var estimateId = Seed();
        using var alice = NewClient();
        await alice.PostAsJsonAsync(
            $"/api/v1/estimate/{estimateId}/attachments",
            new { path = "provider-doc.pdf" },
            TestContext.Current.CancellationToken);
        using var bob = NewClient("bob");

        var response = await DeleteAsync(
            bob, estimateId, "provider-doc.pdf", TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(["provider-doc.pdf"], AttachedPaths(estimateId));
    }

    [Fact]
    public async Task Parties_can_list_path_attachments_without_file_ids()
    {
        var estimateId = Seed();
        using var alice = NewClient();
        await alice.PostAsJsonAsync(
            $"/api/v1/estimate/{estimateId}/attachments",
            new { path = "provider-doc.pdf" },
            TestContext.Current.CancellationToken);

        foreach (var subject in new[] { "alice", "bob" })
        {
            using var http = NewClient(subject);
            var response = await http.GetAsync(
                $"/api/v1/estimate/{estimateId}/attachments",
                TestContext.Current.CancellationToken);
            var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            using var doc = JsonDocument.Parse(body);
            var item = Assert.Single(doc.RootElement.EnumerateArray());
            Assert.Equal("provider-doc.pdf", item.GetProperty("path").GetString());
            Assert.Equal("alice", item.GetProperty("ownerId").GetString());
            Assert.Equal("alice", item.GetProperty("ownerName").GetString());
            Assert.False(item.TryGetProperty("fileId", out _));
        }
    }

    [Fact]
    public async Task Third_party_cannot_list_attachments()
    {
        var estimateId = Seed();
        using var carol = NewClient("carol");

        var response = await carol.GetAsync(
            $"/api/v1/estimate/{estimateId}/attachments",
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Listing_an_unknown_estimate_returns_404()
    {
        _fixture.ResetAndSeedActivityGraph();
        using var http = NewClient();
        var response = await http.GetAsync(
            "/api/v1/estimate/999999/attachments",
            TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
