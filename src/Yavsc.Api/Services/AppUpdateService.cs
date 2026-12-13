using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using Yavsc.Abstract.Updates;

namespace Yavsc.Api.Services;

public sealed class AppUpdateService(
    HttpClient http,
    IOptions<PostItUpdateOptions> options,
    ILogger<AppUpdateService> logger) : IAppUpdateService
{
    public async Task<AppUpdateResponse> GetAndroidUpdateAsync(
        string currentVersion,
        string architecture,
        bool includePrerelease,
        CancellationToken ct)
    {
        if (!ApplicationSemanticVersion.TryParse(currentVersion, out var current))
            throw new ArgumentException("La version courante n'est pas SemVer.", nameof(currentVersion));

        var settings = options.Value;
        var baseUrl = settings.ForgejoBaseUrl.TrimEnd('/');
        var repository = settings.Repository.Trim('/');
        var uri = $"{baseUrl}/api/v1/repos/{repository}/releases?limit={settings.ReleasePageSize}";
        var releases = await http.GetFromJsonAsync<List<ForgejoRelease>>(uri, ct).ConfigureAwait(false)
            ?? [];
        var assetName = architecture switch
        {
            "arm64" => "PostIt.Android-arm64.apk",
            "x64" => "PostIt.Android-x64.apk",
            _ => throw new ArgumentException("Architecture Android non prise en charge.", nameof(architecture))
        };

        var candidates = releases
            .Where(release => !release.Draft
                && (includePrerelease || !release.Prerelease)
                && ApplicationSemanticVersion.TryParse(release.TagName, out _))
            .Select(release => (Release: release, Version: Parse(release.TagName)))
            .Where(candidate => candidate.Version.CompareTo(current) > 0)
            .Where(candidate => candidate.Release.Assets.Any(asset =>
                string.Equals(asset.Name, assetName, StringComparison.Ordinal)))
            .OrderByDescending(candidate => candidate.Version)
            .ToList();

        var selected = candidates.FirstOrDefault();
        if (selected.Release is null)
            return new AppUpdateResponse(false, null, null, null, false);

        var asset = selected.Release.Assets.First(item =>
            string.Equals(item.Name, assetName, StringComparison.Ordinal));
        logger.LogInformation(
            "PostIt Android update {Version} selected for {CurrentVersion} ({Architecture}, insider: {Insider}).",
            selected.Release.TagName, currentVersion, architecture, includePrerelease);
        return new AppUpdateResponse(
            true,
            selected.Release.TagName,
            asset.BrowserDownloadUrl,
            selected.Release.PublishedAt,
            selected.Release.Prerelease);
    }

    private static ApplicationSemanticVersion Parse(string version)
        => ApplicationSemanticVersion.TryParse(version, out var parsed)
            ? parsed
            : throw new FormatException($"Version Forgejo invalide : {version}");

    private sealed record ForgejoRelease(
        [property: JsonPropertyName("tag_name")] string TagName,
        [property: JsonPropertyName("draft")] bool Draft,
        [property: JsonPropertyName("prerelease")] bool Prerelease,
        [property: JsonPropertyName("published_at")] DateTimeOffset? PublishedAt,
        [property: JsonPropertyName("assets")] IReadOnlyList<ForgejoAsset> Assets);

    private sealed record ForgejoAsset(
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("browser_download_url")] string BrowserDownloadUrl);
}
