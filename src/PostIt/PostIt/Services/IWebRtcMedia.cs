using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Yavsc.Abstract.Chat.Calls;

namespace PostIt.Services;

public sealed record WebRtcMediaConfiguration(CallIceServer[] IceServers, bool RelayOnly,
    bool Caller, string Camera, string Microphone, bool AudioOnly = false);

public sealed record WebRtcMediaStatus(string ConnectionState, string? LocalCandidateType,
    long AudioPackets, long VideoFrames, bool LocalVideoRendered = false, bool RemoteVideoRendered = false)
{
    public bool HasRemoteMedia => ConnectionState == "connected" && AudioPackets > 0 && VideoFrames > 0;
}

public sealed record GroupWebRtcMediaConfiguration(
    CallMediaAccess Access,
    string Camera,
    string Microphone,
    bool VideoEnabled = false,
    int ReceiveSlots = 8);

public sealed record GroupWebRtcMediaStatus(
    string PublishState,
    string SubscribeState,
    string? PublishCandidateType,
    string? SubscribeCandidateType,
    long AudioPackets,
    long VideoPackets = 0);

public sealed record GroupWebRtcRemoteVideo(int Slot, Control View);

public interface IWebRtcMedia : IAsyncDisposable
{
    Control LocalVideo { get; }
    Control RemoteVideo { get; }
    event Action<CallSignal>? Signal;
    event Action<WebRtcMediaStatus>? StatusChanged;
    Task Completion { get; }
    Task StartAsync(WebRtcMediaConfiguration configuration, CancellationToken ct);
    Task HandleSignalAsync(CallSignal signal, CancellationToken ct);
}

public interface IGroupWebRtcMedia : IAsyncDisposable
{
    Control? LocalVideo { get; }
    IReadOnlyList<GroupWebRtcRemoteVideo> RemoteVideos { get; }
    event Action<GroupWebRtcMediaStatus>? StatusChanged;
    Task Completion { get; }
    Task StartAsync(GroupWebRtcMediaConfiguration configuration, CancellationToken ct);
    Task RefreshSubscriptionAsync(CallMediaAccess access, CancellationToken ct);
    void SetMuted(bool muted);
}

public interface IWebRtcCallSignaling : ILanCallSignaling
{
    Task<CallSession> InviteAsync(string room, string user, CancellationToken ct = default);
    Task<CallSession> InviteAudioAsync(string room, string user, CancellationToken ct = default);
    Task<CallSession> InviteGroupAsync(
        string room, IReadOnlyList<string> users, CancellationToken ct = default) =>
        Task.FromException<CallSession>(new NotSupportedException("Group calls are unavailable on this client."));

    Task<CallSession> InviteGroupAudioAsync(
        string room, IReadOnlyList<string> users, CancellationToken ct = default) =>
        Task.FromException<CallSession>(new NotSupportedException("Group calls are unavailable on this client."));

    Task<CallMediaAccess> GetGroupMediaAccessAsync(
        Guid callId, CancellationToken ct = default) =>
        Task.FromException<CallMediaAccess>(new NotSupportedException("Group calls are unavailable on this client."));
}
