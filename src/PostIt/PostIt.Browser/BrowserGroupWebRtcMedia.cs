using System;
using System.Runtime.InteropServices.JavaScript;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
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
            case "closed":
                _completion.TrySetResult();
                break;
            case "error":
                throw new InvalidOperationException(root.GetProperty("message").GetString());
            default:
                throw new InvalidOperationException("Unknown group WebRTC message.");
        }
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
