using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Yavsc.Blogs.Tests.Fixtures;
using Yavsc.Models;
using Yavsc.Models.Billing;
using Yavsc.Models.Blog;
using Yavsc.Models.Relationship;
using Yavsc.Models.Workflow;
using Yavsc.Tests.Shared;
using Yavsc.Server.Helpers;

namespace Yavsc.Blogs.Tests;

/// <summary>
/// Integration tests for the personal-storage file endpoints
/// (<c>api/v1/fs</c>) served by <c>FileSystemApiController</c> on the
/// Blogs host.
///
/// <para>Uploads stay on disk under the owner's login and return no
/// database identifier. Listing, rename, delete and quota accounting use
/// the relative path; bytes are consumed from the existing static-file
/// surface by path.</para>
/// </summary>
[Trait("Category", "non-reg")]
[Collection("Yavsc Blogs")]
public sealed class FileSystemApiTests : IClassFixture<BlogsWebServerFixture>
{
    private readonly BlogsWebServerFixture _fixture;

    public FileSystemApiTests(BlogsWebServerFixture fixture)
    {
        _fixture = fixture;
    }

    private HttpClient NewClient(string subject = "alice", string? name = null)
    {
        var handler = new HttpClientHandler
        {
            ServerCertificateCustomValidationCallback = (_, _, _, _) => true
        };
        var http = new HttpClient(handler)
        {
            BaseAddress = new Uri(_fixture.Addresses.First(a => a.StartsWith("https://")))
        };
        // Pass a distinct name to mirror production (sub = GUID, name =
        // login); defaults to subject for the existing tests where the
        // two are equal.
        http.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", TestTokenIssuer.Issue(subject, name: name));
        return http;
    }

    private static string PhysicalFile(BlogsWebServerFixture fixture, string owner, string fileName) =>
        Path.Combine(fixture.BlogFilesRoot, owner, fileName);

    /// <summary>Write a physical file into the owner's personal space,
    /// so <c>GetFile</c> can stream it back. Creates the directory if
    /// needed.</summary>
    private static void WritePhysicalFile(BlogsWebServerFixture fixture, string owner, string fileName, byte[] content)
    {
        var path = PhysicalFile(fixture, owner, fileName);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, content);
    }

    [Theory]
    [InlineData("note.txt", "note.txt")]
    [InlineData("INSC_E03686381_SCHNEIDER_000113378AA__Troisi\u00e8me__.PDF",
        "INSC_E03686381_SCHNEIDER_000113378AA__Troisi_232me__.PDF")]
    public async Task Post_fs_creates_only_the_disk_file_without_an_uploaded_file_id(
        string originalName, string storedName)
    {
        _fixture.ResetDatabase();
        // DiskQuota must be non-zero: ReceiveUserFile flags QuotaOffense
        // once usage >= DiskQuota, and the controller skips the metadata
        // row when QuotaOffense is set. A fresh user has quota 0.
        _fixture.SeedUser("alice", u => u.DiskQuota = 10_000_000);

        var payload = System.Text.Encoding.UTF8.GetBytes("hello personal storage");

        using var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(payload);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("text/plain");
        form.Add(fileContent, "file", originalName);

        using var http = NewClient("alice");
        var response = await http.PostAsync("/api/v1/fs", form, TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(response.StatusCode == HttpStatusCode.OK,
            $"Expected 200, got {(int)response.StatusCode} ({response.StatusCode}): {body}");

        using var doc = JsonDocument.Parse(body);
        var item = Assert.Single(doc.RootElement.EnumerateArray());
        Assert.False(item.TryGetProperty("fileId", out _));
        Assert.Equal(storedName, item.GetProperty("fileName").GetString());
        Assert.False(item.GetProperty("quotaOffense").GetBoolean());

        using var scope = _fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Empty(db.UploadedFiles.Where(u => u.OwnerId == "alice"));

        Assert.True(File.Exists(PhysicalFile(_fixture, "alice", storedName)),
            "Expected the uploaded file on disk under the owner's personal root");
    }

    [Fact]
    public async Task Same_size_replacement_is_admitted_near_the_limit_and_renaming_keeps_refundability()
    {
        _fixture.ResetDatabase();
        const string owner = "storage-replacement";
        _fixture.SeedUser(owner, u => u.DiskQuota = 10_000_000);
        using var http = NewClient(owner);
        var ct = TestContext.Current.CancellationToken;
        async Task Upload()
        {
            using var form = new MultipartFormDataContent();
            form.Add(new ByteArrayContent(new byte[1048576]), "file", "original.bin");
            using var response = await http.PostAsync("/api/v1/fs", form, ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
        await Upload();
        using (var scope = _fixture.Services.CreateScope())
        {
            var policy = scope.ServiceProvider.GetRequiredService<Microsoft.Extensions.Options.IOptions<Yavsc.Settings.ResourceUsageOptions>>().Value;
            var cpu = (policy.DefaultLimit - policy.StorageMbWeight * 1.5m) / policy.CpuSecondWeight;
            await ResourceUsageTracker.RecordAsync(scope.ServiceProvider.GetRequiredService<ApplicationDbContext>(),
                owner, owner, cpuSeconds: cpu, cancellationToken: ct);
        }
        await Upload();
        using var moved = await http.PostAsync("/api/fsc/mvf",
            new StringContent("""{"id":"original.bin","to":"renamed.bin"}""", System.Text.Encoding.UTF8, "application/json"), ct);
        Assert.Equal(HttpStatusCode.OK, moved.StatusCode);
        using var deleted = await http.DeleteAsync("/api/v1/fs/renamed.bin", ct);
        Assert.Equal(HttpStatusCode.OK, deleted.StatusCode);
        using var verify = _fixture.Services.CreateScope();
        var db = verify.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(0m, (await db.ResourceUsageRecords.SingleAsync(r => r.UserId == owner, ct)).StorageMb);
        Assert.Empty(await db.ResourceStorageRecords.Where(r => r.UserId == owner).ToListAsync(ct));
    }

    [Fact]
    public async Task Replacement_and_deletion_refund_tracked_storage_but_not_a_legacy_file()
    {
        _fixture.ResetDatabase();
        const string owner = "storage-refunds";
        _fixture.SeedUser(owner, u => u.DiskQuota = 10_000_000);
        using var http = NewClient(owner);
        var ct = TestContext.Current.CancellationToken;
        async Task Upload(int length)
        {
            using var form = new MultipartFormDataContent();
            form.Add(new ByteArrayContent(new byte[length]), "file", "refunded.bin");
            using var response = await http.PostAsync("/api/v1/fs", form, ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
        await Upload(2 * 1048576);
        await Upload(1048576);
        using (var scope = _fixture.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            Assert.Equal(1m, (await db.ResourceUsageRecords.SingleAsync(r => r.UserId == owner, ct)).StorageMb);
            Assert.Equal(1048576L, (await db.ResourceStorageRecords.SingleAsync(r => r.UserId == owner, ct)).Bytes);
            await ResourceUsageTracker.RecordAsync(db, owner, owner, cpuSeconds: 20000m, cancellationToken: ct);
        }
        using var deleted = await http.DeleteAsync("/api/v1/fs/refunded.bin", ct);
        Assert.Equal(HttpStatusCode.OK, deleted.StatusCode);
        Assert.False(File.Exists(PhysicalFile(_fixture, owner, "refunded.bin")));
        WritePhysicalFile(_fixture, owner, "legacy.bin", new byte[1048576]);
        using var legacy = await http.DeleteAsync("/api/v1/fs/legacy.bin", ct);
        Assert.Equal(HttpStatusCode.OK, legacy.StatusCode);
        using var verify = _fixture.Services.CreateScope();
        var final = verify.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var usage = await final.ResourceUsageRecords.SingleAsync(r => r.UserId == owner, ct);
        Assert.Equal(0m, usage.StorageMb);
        Assert.Equal(20000m, usage.CpuSeconds);
        Assert.Empty(await final.ResourceStorageRecords.Where(r => r.UserId == owner).ToListAsync(ct));
    }

    [Fact]
    public async Task Upload_is_refused_before_writing_when_known_storage_would_exceed_quota()
    {
        _fixture.ResetDatabase();
        _fixture.SeedUser("storage-quota-user", u => u.DiskQuota = 10_000_000);
        using (var scope = _fixture.Services.CreateScope())
            await ResourceUsageTracker.RecordAsync(
                scope.ServiceProvider.GetRequiredService<ApplicationDbContext>(),
                "storage-quota-user", "storage-quota-user", cpuSeconds: 9999.8m,
                cancellationToken: TestContext.Current.CancellationToken);

        const string fileName = "quota-refused-file.txt";
        using var form = new MultipartFormDataContent();
        form.Add(new ByteArrayContent(new byte[1048576]), "file", fileName);
        using var http = NewClient("storage-quota-user");
        using var response = await http.PostAsync("/api/v1/fs", form, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.Contains("resource_quota_exceeded",
            await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.False(File.Exists(PhysicalFile(_fixture, "storage-quota-user", fileName)));
        using var finalScope = _fixture.Services.CreateScope();
        var db = finalScope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Empty(db.UploadedFiles.Where(f => f.OwnerId == "storage-quota-user"));
        var record = await db.ResourceUsageRecords.SingleAsync(
            r => r.UserId == "storage-quota-user", TestContext.Current.CancellationToken);
        Assert.Equal(0m, record.ApiCalls);
        Assert.Equal(0m, record.StorageMb);
    }

    /// <summary>
    /// Regression for the "Mes fichiers" page listing nothing: the
    /// personal-storage tree is keyed by the user's <b>login</b>
    /// (<c>UserName</c>) — <c>EnsureDestinationDirectory</c> writes
    /// under <c>{Blog}/{name-claim}</c>, the download endpoint and
    /// avatar paths use <c>user.UserName</c> — but <c>GET api/v1/fs</c>
    /// passed <c>User.GetUserId()</c> (the <c>sub</c> claim, a GUID in
    /// production) to <c>GetUserFiles</c>, so the listing looked under
    /// <c>{Blog}/{sub-GUID}</c>, an empty tree. This test decouples
    /// <c>sub</c> from the login (mirroring production) and asserts the
    /// listing returns the file stored under the login.
    /// </summary>
    [Fact]
    public async Task Get_fs_lists_files_stored_under_the_user_login()
    {
        _fixture.ResetDatabase();
        // sub = "alice-sub" (GUID-like), login = "alice" — the shape
        // ProfileService mints in production.
        _fixture.SeedUser("alice", u =>
        {
            u.Id = "alice-sub";
            u.DiskQuota = 10_000_000;
        });

        var payload = System.Text.Encoding.UTF8.GetBytes("list me");

        using var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(payload);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("text/plain");
        form.Add(fileContent, "file", "note.txt");

        // Upload with a token whose sub is the GUID-like id and whose
        // name is the login — EnsureDestinationDirectory keys off "name".
        using (var http = NewClient("alice-sub", name: "alice"))
        {
            var post = await http.PostAsync("/api/v1/fs", form, TestContext.Current.CancellationToken);
            var postBody = await post.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            Assert.True(post.StatusCode == HttpStatusCode.OK,
                $"Upload failed: {(int)post.StatusCode} ({post.StatusCode}): {postBody}");
        }

        // The file landed under the login, not the subject.
        Assert.True(File.Exists(PhysicalFile(_fixture, "alice", "note.txt")),
            "Expected the uploaded file under {BlogFilesRoot}/alice/note.txt (the login)");
        Assert.False(Directory.Exists(Path.Combine(_fixture.BlogFilesRoot, "alice-sub")),
            "The subject-named directory must NOT exist — storage is keyed by the login");

        // GET /api/v1/fs must list under the login and find the file.
        using var get = NewClient("alice-sub", name: "alice");
        var response = await get.GetAsync("/api/v1/fs", TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(response.StatusCode == HttpStatusCode.OK,
            $"List failed: {(int)response.StatusCode} ({response.StatusCode}): {body}");

        using var doc = JsonDocument.Parse(body);
        Assert.True(doc.RootElement.TryGetProperty("files", out var filesEl),
            $"Response has no 'files' property. Body: {body}");
        var names = filesEl.EnumerateArray().Select(f => f.GetProperty("name").GetString()).ToArray();
        Assert.Contains("note.txt", names);

        var noteEntry = filesEl.EnumerateArray()
            .First(f => f.GetProperty("name").GetString() == "note.txt");
        Assert.False(noteEntry.TryGetProperty("id", out _));
    }

    /// <summary>
    /// Regression for the "delete returns 40x yet the file is gone"
    /// report: <c>DeleteUserDirOrFile</c> read <c>FileInfo.Length</c>
    /// <b>after</b> <c>fi.Delete()</c>, and <c>FileInfo.Length</c>
    /// throws <c>FileNotFoundException</c> once the file no longer
    /// exists. The controller's <c>catch</c> turned that into a 400
    /// even though the file had already been removed — the user saw
    /// "le fichier n'existe pas sur le serveur" while the delete in
    /// fact succeeded. This test asserts a clean 200 and that the
    /// file is gone from disk.
    /// </summary>
    [Fact]
    public async Task Delete_fs_removes_the_file_and_returns_200()
    {
        _fixture.ResetDatabase();
        _fixture.SeedUser("alice");

        var bytes = System.Text.Encoding.UTF8.GetBytes("delete me");
        WritePhysicalFile(_fixture, "alice", "doomed.txt", bytes);

        using var http = NewClient("alice");
        var response = await http.DeleteAsync(
            "/api/v1/fs/doomed.txt", TestContext.Current.CancellationToken);
        var body = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.True(response.StatusCode == HttpStatusCode.OK,
            $"Expected 200, got {(int)response.StatusCode} ({response.StatusCode}): {body}");
        Assert.False(File.Exists(PhysicalFile(_fixture, "alice", "doomed.txt")),
            "The file must be gone from disk after a successful delete.");
    }
}