using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using IdentityModel.OidcClient.Browser;
using System.Runtime.InteropServices.JavaScript;

internal sealed class BrowserOidcBrowser : IBrowser
{
    private static readonly TimeSpan CallbackTimeout = TimeSpan.FromMinutes(3);

    public async Task<BrowserResult> InvokeAsync(
        BrowserOptions options,
        CancellationToken cancellationToken = default)
    {
        if (options is null)
            throw new ArgumentNullException(nameof(options));
        if (string.IsNullOrWhiteSpace(options.StartUrl))
            return Error("BrowserOptions.StartUrl is empty.");
        if (!Uri.TryCreate(options.EndUrl, UriKind.Absolute, out var callbackUri))
            return Error("BrowserOptions.EndUrl must be an absolute callback URI.");

        try
        {
            var resultJson = await BrowserAuthenticationInterop.NavigateAndWaitAsync(
                options.StartUrl,
                callbackUri.GetLeftPart(UriPartial.Path),
                (int)CallbackTimeout.TotalMilliseconds).WaitAsync(cancellationToken);
            using var document = JsonDocument.Parse(resultJson);
            var root = document.RootElement;
            var kind = root.GetProperty("kind").GetString();

            if (kind == "cancel")
                return new BrowserResult { ResultType = BrowserResultType.UserCancel };
            if (kind == "timeout")
                return new BrowserResult
                {
                    ResultType = BrowserResultType.Timeout,
                    Error = "Timed out waiting for the browser authentication callback."
                };
            if (kind != "success"
                || !root.TryGetProperty("response", out var responseElement)
                || !Uri.TryCreate(responseElement.GetString(), UriKind.Absolute, out var responseUri)
                || !string.Equals(responseUri.GetLeftPart(UriPartial.Path),
                    callbackUri.GetLeftPart(UriPartial.Path), StringComparison.Ordinal))
            {
                return Error("The browser returned an unexpected authentication callback.");
            }

            return new BrowserResult
            {
                ResultType = BrowserResultType.Success,
                Response = responseUri.ToString()
            };
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new BrowserResult { ResultType = BrowserResultType.UserCancel };
        }
        catch (JSException ex)
        {
            return Error($"Browser authentication failed: {ex.Message}");
        }
        finally
        {
            BrowserAuthenticationInterop.CloseLoginPopup();
        }
    }

    private static BrowserResult Error(string message) => new()
    {
        ResultType = BrowserResultType.UnknownError,
        Error = message
    };
}

internal static partial class BrowserAuthenticationInterop
{
    [JSImport("getCallbackUri", "PostIt.Browser.Auth")]
    internal static partial string GetCallbackUri();

    [JSImport("openLoginPopup", "PostIt.Browser.Auth")]
    internal static partial bool OpenLoginPopup();

    [JSImport("closeLoginPopup", "PostIt.Browser.Auth")]
    internal static partial void CloseLoginPopup();

    [JSImport("navigateAndWait", "PostIt.Browser.Auth")]
    internal static partial Task<string> NavigateAndWaitAsync(
        string startUrl,
        string callbackPath,
        int timeoutMilliseconds);
}
