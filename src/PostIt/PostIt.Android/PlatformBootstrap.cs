using PostIt.Services;
using PostIt.Android.Services;

namespace PostIt.Android;

/// <summary>
/// One-shot platform bootstrap. Called from
/// <see cref="MainActivity.OnCreate"/> so that the shared OIDC login
/// path sees the Android-specific redirect URI and a working
/// <c>IBrowser</c> (Chrome Custom Tabs) without referencing Android
/// APIs from the shared library.
/// </summary>
internal static class PlatformBootstrap
{
    internal static void InitPlatform()
    {
        Platform.CreateBrowser = () =>
        {
            var activity = MainActivity.Current;
            return activity is null ? null : new AndroidSystemBrowser(activity);
        };

        Platform.CreateServiceProvider = AndroidServiceProvider.GetOrCreate;
        Platform.InstallAppUpdateAsync = AndroidPackageInstaller.InstallAsync;
        Platform.BackgroundChatService = AndroidBackgroundChatService.Instance;
        Platform.ShowSoftKeyboard = MainActivity.ShowSoftKeyboard;
        Platform.TryGetCurrentLocationAsync = AndroidCurrentLocationProvider.TryGetCurrentLocationAsync;
        Platform.CreateVideoSurface = (player, replay, keepControlsVisible, playbackFailed) =>
            new AndroidVideoSurface(player, replay, showControls: true, keepControlsVisible, playbackFailed);
        if (System.OperatingSystem.IsAndroidVersionAtLeast(26))
        {
            Platform.CreateWebRtcMedia = () => System.OperatingSystem.IsAndroidVersionAtLeast(26)
                ? new AndroidWebRtcMedia()
                : throw new System.PlatformNotSupportedException("Android 8 requis pour WebRTC.");
            Platform.CreateGroupWebRtcMedia = () => System.OperatingSystem.IsAndroidVersionAtLeast(26)
                ? new AndroidGroupWebRtcMedia()
                : throw new System.PlatformNotSupportedException("Android 8 requis pour les appels de groupe.");
            Platform.GetWebRtcDevices = AndroidLanCallMedia.GetDevices;
            Platform.GetLanCallDevices = AndroidLanCallMedia.GetDevices;
            Platform.CreateLanCallMedia = (address, port) =>
                System.OperatingSystem.IsAndroidVersionAtLeast(26)
                    ? new AndroidLanCallMedia(address, port)
                    : throw new System.PlatformNotSupportedException("Android 8 requis pour les appels LAN.");
            Platform.GetPodcastCaptureDevices = AndroidPodcastCapture.GetDevices;
            Platform.RequestPodcastPermissionsAsync = AndroidPodcastCapture.RequestPermissionsAsync;
            Platform.CreatePodcastCaptureAsync = AndroidPodcastCapture.StartAsync;
            Platform.CreateAudioPodcastCaptureAsync = AndroidPodcastCapture.StartAudioPodcastAsync;
            Platform.CreatePodcastPreviewAsync = AndroidPodcastCapture.StartPreviewAsync;
            Platform.CreateBlurredPodcastCaptureAsync = AndroidPodcastCapture.StartBlurredAsync;
            Platform.CreateBlurredPodcastPreviewAsync = AndroidPodcastCapture.StartBlurredPreviewAsync;
        }
    }
}
