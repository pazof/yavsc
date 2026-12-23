using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Android.Content;
using Android.Runtime;
using Avalonia.Android;
using Avalonia.Controls;
using Avalonia.Platform;
using PostIt.Services;
using Yavsc.Abstract.Chat.Calls;

namespace PostIt.Android.Services;

internal sealed class AndroidGroupWebRtcMedia : IGroupWebRtcMedia
{
    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(30)
    };
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly Peer _peer = new(MainActivity.Current
        ?? throw new InvalidOperationException("Activité Android indisponible."));
    private readonly Surface _localVideo;
    private readonly GroupWebRtcRemoteVideo[] _remoteVideos;
    private readonly CancellationTokenSource _lifetime = new();
    private TaskCompletionSource _ready =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _closed =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private CallMediaAccess? _access;
    private Uri? _publishResource;
    private Uri? _subscribeResource;
    private int _answerCount;
    private Task? _poll;
    private bool _disposed;

    public event Action<GroupWebRtcMediaStatus>? StatusChanged;
    public Task Completion => _closed.Task;
    public Control LocalVideo => _localVideo;
    public IReadOnlyList<GroupWebRtcRemoteVideo> RemoteVideos => _remoteVideos;

    public AndroidGroupWebRtcMedia()
    {
        _localVideo = new Surface(_peer.GetView("localView"));
        _remoteVideos = Enumerable.Range(0, 8)
            .Select(slot => new GroupWebRtcRemoteVideo(
                slot, new Surface(_peer.GetRemoteView(slot))))
            .ToArray();
    }

    public async Task StartAsync(
        GroupWebRtcMediaConfiguration configuration, CancellationToken ct)
    {
        var activity = MainActivity.Current
            ?? throw new InvalidOperationException("Activité Android indisponible.");
        await PodcastPermissions.EnsureAsync(activity, microphone: true, ct,
            notifications: false, camera: configuration.VideoEnabled);
        if (!MainActivity.IsForeground)
            throw new InvalidOperationException("Revenez dans PostIt pour demarrer l'appel de groupe.");
        _access = configuration.Access;
        _poll = Task.Run(PollAsync);
        var relayOnly = configuration.Access.IceServers.Length > 0 &&
            configuration.Access.IceServers.SelectMany(server => server.Urls).All(WebRtcPrivacy.IsTurn);
        _peer.Command(JsonSerializer.Serialize(new
        {
            command = "start",
            configuration = new
            {
                configuration.Access.IceServers,
                relayOnly,
                configuration.Camera,
                configuration.VideoEnabled
            }
        }, JsonOptions));
        await _ready.Task.WaitAsync(ct);
    }

    public async Task RefreshSubscriptionAsync(
        CallMediaAccess access, CancellationToken ct)
    {
        await DeleteAsync(_subscribeResource, _access?.SubscribeToken, ct);
        _subscribeResource = null;
        _access = access;
        _answerCount = 1;
        _ready = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        _peer.Command("{\"command\":\"refresh-subscribe\"}");
        await _ready.Task.WaitAsync(ct);
    }

    public void SetMuted(bool muted) =>
        _peer.Command(JsonSerializer.Serialize(new { command = "mute", muted }, JsonOptions));

    private async Task PollAsync()
    {
        var stats = Stopwatch.StartNew();
        try
        {
            while (!_lifetime.IsCancellationRequested)
            {
                while (_peer.Poll() is { } message)
                {
                    if (await ProcessMessageAsync(message, _lifetime.Token))
                        break;
                }
                if (stats.Elapsed >= TimeSpan.FromSeconds(1))
                {
                    _peer.Command("{\"command\":\"stats\"}");
                    stats.Restart();
                }
                await Task.Delay(20, _lifetime.Token);
            }
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception error)
        {
            _ready.TrySetException(error);
            _closed.TrySetException(error);
        }
    }

    private async Task<bool> ProcessMessageAsync(string message, CancellationToken ct)
    {
        using var document = JsonDocument.Parse(message);
        var root = document.RootElement;
        switch (root.GetProperty("type").GetString())
        {
            case "offer":
                var direction = root.GetProperty("direction").GetString();
                var access = _access ?? throw new InvalidOperationException("SFU access unavailable.");
                if (direction is "publish" or "subscribe")
                    await ExchangeAsync(direction, root.GetProperty("sdp").GetString()
                        ?? throw new InvalidOperationException("Missing SDP offer."), access, ct);
                return false;
            case "status":
                StatusChanged?.Invoke(root.GetProperty("status")
                    .Deserialize<GroupWebRtcMediaStatus>(JsonOptions)
                    ?? throw new InvalidOperationException("Missing SFU status."));
                return false;
            case "error":
                throw new InvalidOperationException(root.GetProperty("message").GetString());
            case "closed":
                _closed.TrySetResult();
                return true;
            default:
                throw new InvalidOperationException("Unknown Android group WebRTC message.");
        }
    }

    private async Task ExchangeAsync(
        string direction, string offer, CallMediaAccess access, CancellationToken ct)
    {
        var publish = direction == "publish";
        using var request = new HttpRequestMessage(HttpMethod.Post, publish
            ? access.WhipUrl
            : access.WhepUrl);
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Bearer", publish ? access.PublishToken : access.SubscribeToken);
        request.Content = new StringContent(offer, Encoding.UTF8, "application/sdp");
        using var response = await Http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        var resource = response.Headers.Location
            ?? throw new InvalidOperationException("SFU resource Location is missing.");
        var absolute = resource.IsAbsoluteUri
            ? resource
            : new Uri(new Uri(publish ? access.WhipUrl : access.WhepUrl), resource);
        if (publish) _publishResource = absolute;
        else _subscribeResource = absolute;
        var answer = await response.Content.ReadAsStringAsync(ct);
        _peer.Command(JsonSerializer.Serialize(new
        {
            command = publish ? "answer-publish" : "answer-subscribe",
            sdp = answer
        }, JsonOptions));
        _answerCount++;
        if (_answerCount == 2) _ready.TrySetResult();
    }

    private static async Task DeleteAsync(
        Uri? resource, string? token, CancellationToken ct)
    {
        if (resource is null || token is null) return;
        using var request = new HttpRequestMessage(HttpMethod.Delete, resource);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await Http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode &&
            response.StatusCode is not System.Net.HttpStatusCode.NotFound)
            response.EnsureSuccessStatusCode();
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            _peer.Command("{\"command\":\"close\"}");
            await _closed.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }
        finally
        {
            await DeleteAsync(_publishResource, _access?.PublishToken, CancellationToken.None);
            await DeleteAsync(_subscribeResource, _access?.SubscribeToken, CancellationToken.None);
            _lifetime.Cancel();
            if (_poll is not null) await _poll;
            _peer.Dispose();
            _lifetime.Dispose();
        }
    }

    private sealed class Peer : IDisposable
    {
        private readonly Java.Lang.Class _type =
            Java.Lang.Class.ForName("fr.pschneider.postit.GroupWebRtcPeer")!;
        private readonly Java.Lang.Object _instance;
        private readonly Java.Lang.Reflect.Method _command;
        private readonly Java.Lang.Reflect.Method _poll;

        public Peer(Context context)
        {
            using var contextType = Java.Lang.Class.FromType(typeof(Context));
            _instance = _type.GetConstructor(contextType)!.NewInstance(context)!;
            using var stringType = Java.Lang.Class.FromType(typeof(Java.Lang.String));
            _command = _type.GetMethod("command", stringType)!;
            _poll = _type.GetMethod("poll")!;
        }

        public void Command(string message)
        {
            using var value = new Java.Lang.String(message);
            _command.Invoke(_instance, value);
        }

        public string? Poll() => _poll.Invoke(_instance)?.ToString();

        public global::Android.Views.View GetRemoteView(int index)
        {
            using var method = _type.GetMethod(
                "remoteView", Java.Lang.Integer.Type!);
            return method!.Invoke(_instance, new Java.Lang.Integer(index))!
                .JavaCast<global::Android.Views.View>()!;
        }

        public global::Android.Views.View GetView(string method)
        {
            using var getter = _type.GetMethod(method);
            return getter!.Invoke(_instance)!.JavaCast<global::Android.Views.View>()!;
        }

        public void Dispose()
        {
            _command.Dispose();
            _poll.Dispose();
            _instance.Dispose();
            _type.Dispose();
        }
    }

    private sealed class Surface(global::Android.Views.View view) : NativeControlHost
    {
        protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent) =>
            new AndroidViewControlHandle(view);
    }
}
