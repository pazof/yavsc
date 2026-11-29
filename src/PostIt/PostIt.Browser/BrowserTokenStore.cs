using System;
using System.Runtime.InteropServices.JavaScript;
using System.Text.Json;
using PostIt.Services;

internal sealed class BrowserTokenStore : ITokenStore
{
    private const string StorageKey = "postit.oidc.tokens";

    public RefreshTokenRecord? Load()
    {
        var json = BrowserTokenStorage.Get(StorageKey);
        return string.IsNullOrWhiteSpace(json)
            ? null
            : JsonSerializer.Deserialize<RefreshTokenRecord>(json);
    }

    public void Save(RefreshTokenRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        BrowserTokenStorage.Set(StorageKey, JsonSerializer.Serialize(record));
    }

    public void Clear() => BrowserTokenStorage.Remove(StorageKey);
}

internal static partial class BrowserTokenStorage
{
    [JSImport("getSessionValue", "PostIt.Browser.Auth")]
    internal static partial string? Get(string key);

    [JSImport("setSessionValue", "PostIt.Browser.Auth")]
    internal static partial void Set(string key, string value);

    [JSImport("removeSessionValue", "PostIt.Browser.Auth")]
    internal static partial void Remove(string key);
}
