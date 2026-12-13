namespace Yavsc.Api.Services;

public sealed class PostItUpdateOptions
{
    public const string SectionName = "PostItUpdates";

    public string ForgejoBaseUrl { get; set; } = "https://forgejo.pschneider.fr";
    public string Repository { get; set; } = "notazof/yavsc";
    public int ReleasePageSize { get; set; } = 100;
}
