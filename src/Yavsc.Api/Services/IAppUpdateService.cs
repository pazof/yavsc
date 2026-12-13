using Yavsc.Abstract.Updates;

namespace Yavsc.Api.Services;

public interface IAppUpdateService
{
    Task<AppUpdateResponse> GetAndroidUpdateAsync(
        string currentVersion,
        string architecture,
        bool includePrerelease,
        CancellationToken ct);
}
