namespace Yavsc.Abstract.Updates;
#nullable enable

/// <summary>Describes the Android package selected as an available PostIt update.</summary>
public sealed record AppUpdateResponse(
    bool Available,
    string? Version,
    string? DownloadUrl,
    DateTimeOffset? PublishedAt,
    bool IsPrerelease);
