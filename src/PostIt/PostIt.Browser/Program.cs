using System.Threading.Tasks;
using System.Runtime.InteropServices.JavaScript;
using Avalonia;
using Avalonia.Browser;
using PostIt;
using PostIt.Services;

internal sealed partial class Program
{
    private static async Task Main(string[] args)
    {
        await JSHost.ImportAsync("PostIt.Browser.Auth", "../auth.js");
        await JSHost.ImportAsync("PostIt.Browser.WebRtc", "../webrtc.js");

        Platform.IsPodcastSupported = true;
        Platform.IsPodcastPlaybackExternal = true;
        Platform.IsPodcastVideoEditingSupported = false;
        Platform.CreateBrowser = () => new BrowserOidcBrowser();
        Platform.CreateTokenStore = () => new BrowserTokenStore();
        Platform.PrepareBrowser = BrowserAuthenticationInterop.OpenLoginPopup;
        Platform.CloseBrowser = BrowserAuthenticationInterop.CloseLoginPopup;
        Platform.AuthenticationRedirectUri = BrowserAuthenticationInterop.GetCallbackUri();
        Platform.LoginRequiresUserGesture = true;
        Platform.CreateWebRtcMedia = () => new BrowserWebRtcMedia();
        Platform.CreateGroupWebRtcMedia = () => new BrowserGroupWebRtcMedia();
        Platform.GetWebRtcDevices = () => new(
            [new CaptureDevice("Caméra par défaut", "default")],
            [new CaptureDevice("Microphone par défaut", "default")]);

        await BuildAvaloniaApp()
            .WithInterFont()
            .StartBrowserAppAsync("out", new BrowserPlatformOptions
            {
                FrameworkAssetPathResolver = fileName => $"../_content/Avalonia.Browser/{fileName}"
            });
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>();
}
