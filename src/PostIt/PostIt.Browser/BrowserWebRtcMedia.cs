using System;
using System.IO;
using System.Runtime.InteropServices.JavaScript;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using PostIt.Services;

internal sealed class BrowserWebRtcMedia : WebRtcNativeMedia
{
    private readonly Image _local = new() { Stretch = Stretch.Uniform };
    private readonly Image _remote = new() { Stretch = Stretch.Uniform };
    private readonly CancellationTokenSource _lifetime = new();
    private Task? _poll;
    private Bitmap? _localBitmap;
    private Bitmap? _remoteBitmap;
    private bool _disposed;

    public override Control LocalVideo => _local;
    public override Control RemoteVideo => _remote;

    protected override async Task StartCoreAsync(
        WebRtcMediaConfiguration configuration, CancellationToken ct)
    {
        await BrowserWebRtcInterop.StartAsync(StartCommand(configuration)).WaitAsync(ct);
        _poll = Task.Run(PollAsync);
    }

    protected override async Task SendCommandAsync(string json, CancellationToken ct)
    {
        BrowserWebRtcInterop.Command(json);
        await Task.CompletedTask;
    }

    protected override void OnFrame(System.Text.Json.JsonElement frame)
    {
        var bytes = Convert.FromBase64String(frame.GetProperty("data").GetString()
            ?? throw new InvalidOperationException("Missing browser video frame."));
        var target = frame.GetProperty("target").GetString();
        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed) return;
            using var stream = new MemoryStream(bytes, writable: false);
            var bitmap = new Bitmap(stream);
            if (target == "local")
            {
                _local.Source = bitmap;
                _localBitmap?.Dispose();
                _localBitmap = bitmap;
            }
            else if (target == "remote")
            {
                _remote.Source = bitmap;
                _remoteBitmap?.Dispose();
                _remoteBitmap = bitmap;
            }
        });
    }

    private async Task PollAsync()
    {
        try
        {
            while (!_lifetime.IsCancellationRequested)
            {
                while (BrowserWebRtcInterop.Poll() is { Length: > 0 } message)
                    ProcessMessage(message);
                await Task.Delay(50, _lifetime.Token);
            }
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception error) { Fail(error); }
    }

    public override async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            BrowserWebRtcInterop.Dispose();
        }
        finally
        {
            _lifetime.Cancel();
            if (_poll is not null) await _poll;
            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                _local.Source = _remote.Source = null;
                _localBitmap?.Dispose();
                _remoteBitmap?.Dispose();
            });
            _lifetime.Dispose();
            Closed();
        }
    }
}

internal static partial class BrowserWebRtcInterop
{
    [JSImport("start", "PostIt.Browser.WebRtc")]
    internal static partial Task StartAsync(string command);

    [JSImport("command", "PostIt.Browser.WebRtc")]
    internal static partial void Command(string command);

    [JSImport("poll", "PostIt.Browser.WebRtc")]
    internal static partial string Poll();

    [JSImport("dispose", "PostIt.Browser.WebRtc")]
    internal static partial void Dispose();
}
