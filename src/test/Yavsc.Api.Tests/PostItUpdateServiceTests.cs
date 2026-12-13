using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Yavsc.Api.Services;

namespace Yavsc.Api.Test;

[Trait("Category", "non-reg")]
public sealed class PostItUpdateServiceTests
{
    [Fact]
    public async Task Stable_channel_ignores_insider_releases()
    {
        var service = CreateService();

        var update = await service.GetAndroidUpdateAsync(
            "1.0.6", "arm64", false, TestContext.Current.CancellationToken);

        Assert.True(update.Available);
        Assert.Equal("1.0.8", update.Version);
        Assert.False(update.IsPrerelease);
    }

    [Fact]
    public async Task Insider_channel_selects_highest_newer_release_with_requested_architecture()
    {
        var service = CreateService();

        var update = await service.GetAndroidUpdateAsync(
            "1.0.8", "x64", true, TestContext.Current.CancellationToken);

        Assert.True(update.Available);
        Assert.Equal("1.0.9-rc2", update.Version);
        Assert.EndsWith("PostIt.Android-x64.apk", update.DownloadUrl);
        Assert.True(update.IsPrerelease);
    }

    [Fact]
    public async Task Current_or_newer_installation_has_no_update()
    {
        var service = CreateService();

        var update = await service.GetAndroidUpdateAsync(
            "1.0.9-rc2", "x64", true, TestContext.Current.CancellationToken);

        Assert.False(update.Available);
        Assert.Null(update.DownloadUrl);
    }

    private static AppUpdateService CreateService()
    {
        var http = new HttpClient(new StubHandler(Releases));
        var options = Options.Create(new PostItUpdateOptions
        {
            ForgejoBaseUrl = "https://forgejo.example",
            Repository = "owner/repository",
            ReleasePageSize = 20
        });
        return new AppUpdateService(http, options, NullLogger<AppUpdateService>.Instance);
    }

    private sealed class StubHandler(string content) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(content, System.Text.Encoding.UTF8, "application/json")
            });
    }

    private const string Releases = """
        [
          {
            "tag_name": "1.1.0-beta1",
            "draft": false,
            "prerelease": true,
            "published_at": "2026-12-12T00:00:00Z",
            "assets": [{"name":"PostIt.Android-arm64.apk","browser_download_url":"https://forgejo.example/arm64.apk"}]
          },
          {
            "tag_name": "1.0.9-rc2",
            "draft": false,
            "prerelease": true,
            "published_at": "2026-12-11T00:00:00Z",
            "assets": [
              {"name":"PostIt.Android-arm64.apk","browser_download_url":"https://forgejo.example/arm64.apk"},
              {"name":"PostIt.Android-x64.apk","browser_download_url":"https://forgejo.example/PostIt.Android-x64.apk"}
            ]
          },
          {
            "tag_name": "1.0.8",
            "draft": false,
            "prerelease": false,
            "published_at": "2026-12-10T00:00:00Z",
            "assets": [
              {"name":"PostIt.Android-arm64.apk","browser_download_url":"https://forgejo.example/stable-arm64.apk"},
              {"name":"PostIt.Android-x64.apk","browser_download_url":"https://forgejo.example/stable-x64.apk"}
            ]
          }
        ]
        """;
}
