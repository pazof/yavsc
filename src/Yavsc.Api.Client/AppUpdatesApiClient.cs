using Yavsc.Abstract.Updates;

namespace Yavsc.Api.Client;

public sealed class AppUpdatesApiClient(IYavscApiClient api, Func<string> baseAddress)
{
    public Task<AppUpdateResponse> GetAndroidAsync(
        string currentVersion,
        string architecture,
        bool insider,
        CancellationToken ct = default)
    {
        var root = new Uri(baseAddress().TrimEnd('/') + "/", UriKind.Absolute);
        var path = "postit/updates/android"
            + "?current=" + Uri.EscapeDataString(currentVersion)
            + "&architecture=" + Uri.EscapeDataString(architecture)
            + "&insider=" + insider.ToString().ToLowerInvariant();
        return api.GetAnonymousAsync<AppUpdateResponse>(new Uri(root, path).AbsoluteUri, ct);
    }
}
