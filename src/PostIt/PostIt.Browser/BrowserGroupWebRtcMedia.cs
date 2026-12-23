using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices.JavaScript;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using PostIt.Services;
using Yavsc.Abstract.Chat.Calls;

internal sealed class BrowserGroupWebRtcMedia : IGroupWebRtcMedia
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly CancellationTokenSource _lifetime = new();
    private readonly TaskCompletionSource _completion =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Task? _poll;
    private bool _disposed;
    private readonly Image _localVideo = new();
    private readonly List<GroupWebRtcRemoteVideo> _remoteVideos =
        Enumerable.Range(0, 8)
            .Select(slot => new GroupWebRtcRemoteVideo(slot, new Image()))
            .ToList();

    public Control? LocalVideo => _localVideo;
    public IReadOnlyList<GroupWebRtcRemoteVideo> RemoteVideos => _remoteVideos;
    public event Action<GroupWebRtcMediaStatus>? StatusChanged;
    public Task Completion => _completion.Task;

    public async Task StartAsync(
        GroupWebRtcMediaConfiguration configuration, CancellationToken ct)
    {
        if (_poll is not null) throw new InvalidOperationException("Group WebRTC already started.");
        await BrowserGroupWebRtcInterop.StartAsync(
            JsonSerializer.Serialize(configuration, JsonOptions)).WaitAsync(ct);
        _poll = Task.Run(PollAsync);
    }

    public async Task RefreshSubscriptionAsync(
        CallMediaAccess access, CancellationToken ct)
    {
        await BrowserGroupWebRtcInterop.RefreshAsync(
            JsonSerializer.Serialize(access, JsonOptions)).WaitAsync(ct);
    }

    public void SetMuted(bool muted) => BrowserGroupWebRtcInterop.SetMuted(muted);

    private async Task PollAsync()
    {
        try
        {
            while (!_lifetime.IsCancellationRequested)
            {
                while (BrowserGroupWebRtcInterop.Poll() is { Length: > 0 } message)
                    ProcessMessage(message);
                await Task.Delay(50, _lifetime.Token);
            }
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception error) { _completion.TrySetException(error); }
    }

    private void ProcessMessage(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        switch (root.GetProperty("type").GetString())
        {
            case "status":
                var status = root.GetProperty("status")
                    .Deserialize<GroupWebRtcMediaStatus>(JsonOptions)
                    ?? throw new InvalidOperationException("Missing group WebRTC status.");
                StatusChanged?.Invoke(status);
                break;
            case "frame":
                DisplayFrame(root);
                break;
            case "closed":
                _completion.TrySetResult();
                break;
            case "error":
                throw new InvalidOperationException(root.GetProperty("message").GetString());
            default:
                throw new InvalidOperationException("Unknown group WebRTC message.");
        }
    }

    private void DisplayFrame(JsonElement frame)
    {
        var bytes = Convert.FromBase64String(frame.GetProperty("data").GetString()
            ?? throw new InvalidOperationException("Missing group video frame."));
        var slot = frame.GetProperty("slot").GetInt32();
        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed || slot < -1 || slot >= _remoteVideos.Count) return;
            using var stream = new MemoryStream(bytes, writable: false);
            var bitmap = new Bitmap(stream);
            var image = slot == -1
                ? _localVideo
                : (Image)_remoteVideos[slot].View;
            if (image.Source is Bitmap previous) previous.Dispose();
            image.Source = bitmap;
        });
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            await BrowserGroupWebRtcInterop.DisposeAsync();
        }
        finally
        {
            _lifetime.Cancel();
            if (_poll is not null) await _poll;
            _lifetime.Dispose();
            _localVideo.Source = null;
            foreach (var video in _remoteVideos)
                if (video.View is Image { Source: Bitmap bitmap })
                    bitmap.Dispose();
            _completion.TrySetResult();
        }
    }
}

internal static partial class BrowserGroupWebRtcInterop
{
    [JSImport("startGroup", "PostIt.Browser.WebRtc")]
    internal static partial Task StartAsync(string configuration);

    [JSImport("refreshGroupSubscription", "PostIt.Browser.WebRtc")]
    internal static partial Task RefreshAsync(string access);

    [JSImport("setGroupMuted", "PostIt.Browser.WebRtc")]
    internal static partial void SetMuted(bool muted);

    [JSImport("pollGroup", "PostIt.Browser.WebRtc")]
    internal static partial string Poll();

    [JSImport("disposeGroup", "PostIt.Browser.WebRtc")]
    internal static partial Task DisposeAsync();
}
