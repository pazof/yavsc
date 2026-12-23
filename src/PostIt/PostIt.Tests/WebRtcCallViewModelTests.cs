using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using PostIt.Services;
using PostIt.ViewModels.Chat;
using Yavsc.Abstract.Chat.Calls;

namespace PostIt.Tests;

[Trait("DependsOn", "Native")]
[Trait("Speed", "Slow")]
[Trait("Category", "non-reg")]
[Collection(AvaloniaUiCollection.Name)]
public sealed class WebRtcCallViewModelTests(AvaloniaUiFixture ui)
{
    private static readonly CallIceServer[] Turn = [new(["turn:localhost:3478"], "temporary", "password")];
    private const string Sdp = "v=0\r\no=- 1 1 IN IP4 127.0.0.1\r\nc=IN IP4 0.0.0.0\r\nm=video 9 UDP/TLS/RTP/SAVPF 96\r\n";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task Outgoing_waits_for_acceptance_and_passes_server_policy_to_native_engine(bool relay)
        => ui.RunAsync(async () =>
    {
        var signaling = new Signaling(relay);
        var media = new Media();
        await using var vm = Configure(signaling, media);
        vm.AllowAddressDisclosure = !relay;
        await vm.InviteCommand.ExecuteAsync(null);
        Assert.True(vm.Busy);
        Assert.Null(media.Configuration);
        signaling.Ready();
        await WaitAsync(() => media.Configuration is not null);
        Assert.Equal(relay, media.Configuration!.RelayOnly);
        Assert.True(media.Configuration.Caller);
        Assert.Same(Turn, media.Configuration.IceServers);
        media.Emit(new("offer", Sdp: Sdp));
        await WaitAsync(() => signaling.Sent.Count == 1);
        signaling.Receive(new("answer", Sdp: Sdp));
        await WaitAsync(() => media.Received.Count == 1);
        await vm.HangupAsync();
        Assert.True(media.Disposed);
        Assert.Null(vm.LocalVideo);
        Assert.False(vm.Busy);
        Assert.Contains(signaling.Call.Id, signaling.EndedCalls);
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task Group_invitation_prepares_participants_without_opening_a_one_to_one_media_engine()
        => ui.RunAsync(async () =>
    {
        var signaling = new Signaling(true);
        var media = new Media();
        await using var vm = Configure(signaling, media);
        vm.Targets = ["bob", "carol"];
        await vm.InviteAudioCommand.ExecuteAsync(null);
        Assert.True(vm.Busy);
        Assert.True(vm.IsGroupCall);
        Assert.Equal(["bob", "carol"], signaling.GroupUsers);
        Assert.Equal(["alice", "bob", "carol"], vm.Participants.Select(participant => participant.UserName));
        Assert.Null(media.Configuration);
        signaling.Ready();
        await WaitAsync(() => vm.Status.Contains("indisponibles"));
        Assert.Null(media.Configuration);
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task Group_audio_starts_whip_whep_media_and_refreshes_on_participant_acceptance()
        => ui.RunAsync(async () =>
    {
        var signaling = new Signaling(true);
        var media = new GroupMedia();
        await using var vm = new WebRtcCallViewModel(
            signaling, () => new Media(), () => media)
        {
            Microphone = new("Mic", "default"),
            Target = "bob",
            Targets = ["bob", "carol"],
            Room = "General"
        };

        await vm.InviteAudioCommand.ExecuteAsync(null);
        await WaitAsync(() => media.Configuration is not null);
        Assert.NotNull(media.Configuration);
        Assert.EndsWith("/whip/call", media.Configuration!.Access.WhipUrl);
        Assert.EndsWith("/whep/call", media.Configuration.Access.WhepUrl);

        signaling.Participant("bob");
        await WaitAsync(() => media.Refreshes.Count == 1);
        await vm.HangupAsync();
        Assert.True(media.Disposed);
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task Group_video_selects_camera_and_exposes_remote_video_tiles()
        => ui.RunAsync(async () =>
    {
        var signaling = new Signaling(false);
        var media = new GroupMedia();
        await using var vm = new WebRtcCallViewModel(
            signaling, () => new Media(), () => media)
        {
            Camera = new("Camera", "/dev/video0"),
            Microphone = new("Mic", "default"),
            Target = "bob",
            Targets = ["bob", "carol"],
            Room = "General",
            AllowAddressDisclosure = true
        };
        Assert.True(vm.CanInviteVideo);
        await vm.InviteCommand.ExecuteAsync(null);
        await WaitAsync(() => media.Configuration is not null);
        Assert.True(media.Configuration!.VideoEnabled);
        Assert.Equal("/dev/video0", media.Configuration.Camera);
        Assert.NotNull(vm.LocalVideo);
        Assert.NotEmpty(vm.GroupVideos);
        await vm.HangupAsync();
    }, TestContext.Current.CancellationToken);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task Audio_call_uses_only_microphone_and_monitors_audio(bool outgoing)
        => ui.RunAsync(async () =>
    {
        var signaling = new Signaling(true);
        var media = new Media();
        await using var vm = Configure(signaling, media);
        vm.Camera = null;
        if (outgoing)
            await vm.InviteAudioCommand.ExecuteAsync(null);
        else
        {
            signaling.InviteAudio();
            await WaitAsync(() => vm.Incoming);
            await vm.AcceptCommand.ExecuteAsync(null);
        }
        Assert.True(vm.AudioOnly);
        if (outgoing) signaling.Ready();
        await WaitAsync(() => media.Configuration is not null);
        Assert.True(media.Configuration!.AudioOnly);
        Assert.Equal("", media.Configuration.Camera);
        Assert.Equal("default", media.Configuration.Microphone);
        Assert.Null(vm.LocalVideo);
        Assert.Null(vm.RemoteVideo);
        media.Report(new("connected", "relay", 20, 0));
        await WaitAsync(() => vm.Status.Contains("Audio WebRTC etabli"));
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task Accepted_mode_mismatch_ends_call_without_opening_media()
        => ui.RunAsync(async () =>
    {
        var signaling = new Signaling(true);
        var media = new Media();
        await using var vm = Configure(signaling, media);
        await vm.InviteAudioCommand.ExecuteAsync(null);
        signaling.Ready(signaling.Call with { DisplayMode = CallDisplayMode.AudioVideo });
        await WaitAsync(() => !vm.Busy);
        Assert.Null(media.Configuration);
        Assert.Single(signaling.EndedCalls);
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task Audio_call_loads_the_remote_avatar_without_blocking_hangup()
        => ui.RunAsync(async () =>
    {
        var signaling = new Signaling(true);
        var media = new Media();
        var avatar = new TaskCompletionSource<Bitmap?>(TaskCreationOptions.RunContinuationsAsynchronously);
        string? requestedUser = null;
        await using var vm = new WebRtcCallViewModel(signaling, () => media, loadAvatar: user =>
        {
            requestedUser = user;
            return avatar.Task;
        })
        { Microphone = new("Mic", "default"), Target = " bob ", Room = "General" };
        await vm.InviteAudioCommand.ExecuteAsync(null);
        signaling.Ready();
        await WaitAsync(() => requestedUser is not null);
        Assert.Equal("bob", requestedUser);
        await vm.HangupAsync();
        avatar.SetResult(null);
        await Task.Delay(20, TestContext.Current.CancellationToken);
        Assert.False(vm.Busy);
        Assert.Null(vm.RemoteAvatar);
        Assert.Equal("", vm.AvatarStatus);
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task Incoming_relay_needs_acceptance_but_never_requires_IP_disclosure()
        => ui.RunAsync(async () =>
    {
        var signaling = new Signaling(true);
        var media = new Media();
        await using var vm = Configure(signaling, media);
        signaling.Invite();
        await WaitAsync(() => vm.Incoming);
        Assert.False(vm.AllowAddressDisclosure);
        Assert.Null(media.Configuration);
        await vm.AcceptCommand.ExecuteAsync(null);
        await WaitAsync(() => media.Configuration is not null);
        Assert.False(media.Configuration!.Caller);
        media.Report(new("connected", "relay", 20, 20));
        await WaitAsync(() => vm.Status.Contains("IP masquee"));
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task Direct_call_without_consent_ends_before_any_capture()
        => ui.RunAsync(async () =>
    {
        var signaling = new Signaling(false);
        var media = new Media();
        await using var vm = Configure(signaling, media);
        await vm.InviteCommand.ExecuteAsync(null);
        Assert.Null(media.Configuration);
        Assert.False(vm.Busy);
        Assert.Contains("consentez", vm.Status);
        Assert.Single(signaling.EndedCalls);
    }, TestContext.Current.CancellationToken);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Missing_TURN_or_policy_downgrade_never_creates_a_native_engine(bool downgrade)
        => ui.RunAsync(async () =>
    {
        var signaling = new Signaling(true);
        var created = false;
        await using var vm = new WebRtcCallViewModel(signaling, () =>
        {
            created = true;
            throw new InvalidOperationException("Should not create media");
        })
        { Camera = new("Camera", "camera"), Microphone = new("Mic", "default"), Target = "bob", Room = "General" };
        await vm.InviteCommand.ExecuteAsync(null);
        signaling.Ready(downgrade ? signaling.Call with { RelayOnly = false } : null,
            downgrade ? Turn : []);
        await WaitAsync(() => !vm.Busy);
        Assert.False(created);
        Assert.Single(signaling.EndedCalls);
    }, TestContext.Current.CancellationToken);

    [Theory]
    [InlineData("hangup")]
    [InlineData("interrupted")]
    [InlineData("ended")]
    [InlineData("background")]
    [InlineData("dispose")]
    public Task All_termination_paths_cancel_in_progress_native_startup(string reason)
        => ui.RunAsync(async () =>
    {
        var signaling = new Signaling(true);
        var media = new Media { DelayStartup = true };
        await using var vm = Configure(signaling, media);
        await vm.InviteCommand.ExecuteAsync(null);
        signaling.Ready();
        await WaitAsync(() => media.Configuration is not null);
        switch (reason)
        {
            case "hangup": await vm.HangupAsync(); break;
            case "interrupted": signaling.Disconnect(); break;
            case "ended": signaling.End(); break;
            case "background": Platform.SuspendPlayback(); break;
            case "dispose": await vm.DisposeAsync(); break;
        }
        await WaitAsync(() => media.Disposed);
        Assert.False(vm.Busy);
        Assert.Null(vm.RemoteVideo);
        Assert.True(media.StartupCancelled);
    }, TestContext.Current.CancellationToken);

    [Theory]
    [InlineData("host")]
    [InlineData("srflx")]
    [InlineData(null)]
    public Task Nonrelay_selected_path_is_rejected_and_media_is_stopped(string? candidateType)
        => ui.RunAsync(async () =>
    {
        var signaling = new Signaling(true);
        var media = new Media();
        await using var vm = Configure(signaling, media);
        await vm.InviteCommand.ExecuteAsync(null);
        signaling.Ready();
        await WaitAsync(() => media.Configuration is not null);
        media.Report(new("connected", candidateType, 20, 20));
        await WaitAsync(() => media.Disposed);
        Assert.Contains("chemin ICE", vm.Status);
    }, TestContext.Current.CancellationToken);

    [Fact]
    public Task Leaking_candidate_is_not_sent_and_fails_closed()
        => ui.RunAsync(async () =>
    {
        var signaling = new Signaling(true);
        var media = new Media();
        await using var vm = Configure(signaling, media);
        await vm.InviteCommand.ExecuteAsync(null);
        signaling.Ready();
        await WaitAsync(() => media.Configuration is not null);
        media.Emit(new("candidate", Candidate: "candidate:1 1 UDP 1 192.0.2.1 1234 typ host",
            SdpMid: "0", SdpMLineIndex: 0));
        await WaitAsync(() => media.Disposed);
        Assert.Empty(signaling.Sent);
        Assert.Contains("candidat", vm.Status);
    }, TestContext.Current.CancellationToken);

    //[AvaloniaFact]
    public async Task Native_failure_is_visible_and_ends_the_server_call()
    {
        var signaling = new Signaling(true);
        var media = new Media();
        await using var vm = Configure(signaling, media);
        await vm.InviteCommand.ExecuteAsync(null);
        signaling.Ready();
        await WaitAsync(() => media.Configuration is not null);
        media.Fail();
        await WaitAsync(() => media.Disposed);
        Assert.Contains("native failure", vm.Status);
        Assert.Single(signaling.EndedCalls);
    }

    [Theory]
    [InlineData("candidate:1 1 UDP 1 192.0.2.1 1234 typ host")]
    [InlineData("candidate:1 1 UDP 1 192.0.2.1 1234 typ srflx")]
    [InlineData("candidate:1 1 UDP 1 192.0.2.1 1234 typ relay raddr 198.51.100.1 rport 1234")]
    public void Privacy_rejects_nonrelay_or_related_address_leaks(string candidate) =>
        Assert.Throws<InvalidOperationException>(() => WebRtcPrivacy.ValidateSignal(
            new("candidate", Candidate: candidate, SdpMid: "0", SdpMLineIndex: 0), true));

  //  [Fact]
    public void Privacy_accepts_redacted_relay_and_rejects_SDP_address_leaks()
    {
        WebRtcPrivacy.ValidateSignal(new("candidate",
            Candidate: "candidate:1 1 UDP 1 192.0.2.1 1234 typ relay raddr 0.0.0.0 rport 0",
            SdpMid: "0", SdpMLineIndex: 0), true);
        WebRtcPrivacy.ValidateSignal(new("offer", Sdp: Sdp), true);
        Assert.Throws<InvalidOperationException>(() =>
            WebRtcPrivacy.ValidateSignal(new("offer", Sdp: Sdp.Replace("0.0.0.0", "198.51.100.1")), true));
    }

    public static bool NativeMediaAvailable => OperatingSystem.IsLinux() &&
        Environment.GetEnvironmentVariable("POSTIT_TEST_NATIVE_WEBRTC") == "1";

    [Fact(Skip = "Requires Linux GStreamer/libnice and POSTIT_TEST_NATIVE_WEBRTC=1",
        SkipUnless = nameof(NativeMediaAvailable))]
    public Task Linux_native_adapters_render_remote_bitmaps_and_receive_audio_in_both_directions()
        => ui.RunAsync(async () =>
    {
        await using var caller = new LinuxWebRtcMedia();
        await using var callee = new LinuxWebRtcMedia();
        var errors = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        void Forward(IWebRtcMedia destination, CallSignal signal) => Dispatcher.UIThread.Post(async () =>
        {
            try { await destination.HandleSignalAsync(signal, timeout.Token); }
            catch (Exception error) { errors.TrySetException(error); }
        });
        caller.Signal += signal => Forward(callee, signal);
        callee.Signal += signal => Forward(caller, signal);
        WebRtcMediaStatus? callerStatus = null, calleeStatus = null;
        caller.StatusChanged += status => callerStatus = status;
        callee.StatusChanged += status => calleeStatus = status;
        await callee.StartAsync(new([], false, false, "test", "test"), timeout.Token);
        await caller.StartAsync(new([], false, true, "test", "test"), timeout.Token);
        while (callerStatus is not { HasRemoteMedia: true } || calleeStatus is not { HasRemoteMedia: true } ||
               ((Image)caller.RemoteVideo).Source is not Bitmap || ((Image)callee.RemoteVideo).Source is not Bitmap)
        {
            if (errors.Task.IsCompleted) await errors.Task;
            if (caller.Completion.IsCompleted) await caller.Completion;
            if (callee.Completion.IsCompleted) await callee.Completion;
            await Task.Delay(20, timeout.Token);
        }
        Assert.Equal(640, ((Bitmap)((Image)caller.RemoteVideo).Source!).PixelSize.Width);
        Assert.Equal(360, ((Bitmap)((Image)callee.RemoteVideo).Source!).PixelSize.Height);
    }, TestContext.Current.CancellationToken);

    private static WebRtcCallViewModel Configure(Signaling signaling, Media media) => new(signaling, () => media)
    { Camera = new("Camera", "camera"), Microphone = new("Mic", "default"), Target = "bob", Room = "General" };

    private static async Task WaitAsync(Func<bool> condition)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        while (!condition()) await Task.Delay(10, timeout.Token);
    }

    private sealed class Media : IWebRtcMedia
    {
        private readonly TaskCompletionSource _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Control LocalVideo { get; } = new Border();
        public Control RemoteVideo { get; } = new Border();
        public event Action<CallSignal>? Signal;
        public event Action<WebRtcMediaStatus>? StatusChanged;
        public Task Completion => _completion.Task;
        public WebRtcMediaConfiguration? Configuration { get; private set; }
        public bool Disposed { get; private set; }
        public bool StartupCancelled { get; private set; }
        public bool DelayStartup { get; init; }
        public List<CallSignal> Received { get; } = [];
        public async Task StartAsync(WebRtcMediaConfiguration configuration, CancellationToken ct)
        {
            Configuration = configuration;
            if (DelayStartup)
            {
                try { await Task.Delay(Timeout.Infinite, ct); }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                { StartupCancelled = true; throw; }
            }
        }
        public Task HandleSignalAsync(CallSignal signal, CancellationToken ct)
        { Received.Add(signal); return Task.CompletedTask; }
        public void Emit(CallSignal signal) => Signal?.Invoke(signal);
        public void Report(WebRtcMediaStatus status) => StatusChanged?.Invoke(status);
        public void Fail() => _completion.TrySetException(new IOException("native failure"));
        public ValueTask DisposeAsync()
        { Disposed = true; _completion.TrySetResult(); return ValueTask.CompletedTask; }
    }

    private sealed class Signaling(bool relay) : IWebRtcCallSignaling
    {
        public event Action<CallSession>? Invitation;
        public event Action<CallAccepted>? Accepted;
        public event Action<CallEnded>? Ended;
        public event Action<Guid, CallSignal>? Signal;
        public event Action? Interrupted;
        public CallSession Call { get; private set; } = new(Guid.NewGuid(), "General", "alice", "bob", relay,
            DateTimeOffset.UtcNow.AddMinutes(1));
        public List<CallSignal> Sent { get; } = [];
        public List<Guid> EndedCalls { get; } = [];
        public string[] GroupUsers { get; private set; } = [];
        public event Action<CallParticipantChanged>? ParticipantChanged;
        public Task<CallSession> InviteAsync(string room, string user, CancellationToken ct = default) => Task.FromResult(Call);
        public Task<CallSession> InviteAudioAsync(string room, string user, CancellationToken ct = default)
        {
            Call = Call with { DisplayMode = CallDisplayMode.AudioOnly };
            return Task.FromResult(Call);
        }
        public Task<CallSession> InviteGroupAsync(
            string room, IReadOnlyList<string> users, CancellationToken ct = default)
        {
            GroupUsers = users.ToArray();
            Call = GroupCall(room, GroupUsers, relay);
            return Task.FromResult(Call);
        }
        public Task<CallSession> InviteGroupAudioAsync(
            string room, IReadOnlyList<string> users, CancellationToken ct = default)
        {
            GroupUsers = users.ToArray();
            Call = GroupCall(room, GroupUsers, relay) with { DisplayMode = CallDisplayMode.AudioOnly };
            return Task.FromResult(Call);
        }
        public Task<CallMediaAccess> GetGroupMediaAccessAsync(
            Guid callId, CancellationToken ct = default) => Task.FromResult(new CallMediaAccess(
                "https://sfu.example.test",
                "https://sfu.example.test/whip/call",
                "https://sfu.example.test/whep/call",
                "publish",
                "subscribe",
                DateTimeOffset.UtcNow.AddMinutes(5),
                Turn));
        public Task<CallSession> InviteLanAsync(string room, string user, CancellationToken ct = default) =>
            throw new InvalidOperationException("Legacy LAN transport must not be used");
        public Task<CallSession> InviteLanAudioAsync(string room, string user, CancellationToken ct = default) =>
            throw new InvalidOperationException("Legacy LAN transport must not be used");
        public Task AcceptAsync(Guid callId, CancellationToken ct = default) { Ready(); return Task.CompletedTask; }
        public Task EndAsync(Guid callId, CancellationToken ct = default)
        { EndedCalls.Add(callId); return Task.CompletedTask; }
        public Task SendAsync(Guid callId, CallSignal signal, CancellationToken ct = default)
        { Sent.Add(signal); return Task.CompletedTask; }
        public void Invite() => Invitation?.Invoke(Call);
        public void InviteAudio()
        {
            Call = Call with { DisplayMode = CallDisplayMode.AudioOnly };
            Invitation?.Invoke(Call);
        }
        public void Ready(CallSession? session = null, CallIceServer[]? servers = null) =>
            Accepted?.Invoke(new(session ?? Call, servers ?? Turn));
        public void Receive(CallSignal signal) => Signal?.Invoke(Call.Id, signal);
        public void End() => Ended?.Invoke(new(Call.Id, "ended"));
        public void Disconnect() => Interrupted?.Invoke();
        public void Participant(string user) => ParticipantChanged?.Invoke(new(
            Call.Id,
            new(user, CallParticipantRole.Invitee, CallParticipantState.Accepted),
            Call));

        private static CallSession GroupCall(string room, string[] users, bool relay) =>
            new(Guid.NewGuid(), room, "alice", users[0], relay,
                DateTimeOffset.UtcNow.AddMinutes(1), CallTransports.Sfu)
            {
                Participants =
                [
                    new("alice", CallParticipantRole.Host, CallParticipantState.Accepted, 0),
                    .. users.Select((user, index) =>
                        new CallParticipant(
                            user, CallParticipantRole.Invitee, CallParticipantState.Invited, index + 1))
                ]
            };
    }

    private sealed class GroupMedia : IGroupWebRtcMedia
    {
        private readonly TaskCompletionSource _completion =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public event Action<GroupWebRtcMediaStatus>? StatusChanged;
        public Task Completion => _completion.Task;
        public Control? LocalVideo { get; } = new Border();
        public IReadOnlyList<GroupWebRtcRemoteVideo> RemoteVideos { get; } =
            [new(1, new Border())];
        public GroupWebRtcMediaConfiguration? Configuration { get; private set; }
        public List<CallMediaAccess> Refreshes { get; } = [];
        public bool Disposed { get; private set; }
        public Task StartAsync(GroupWebRtcMediaConfiguration configuration, CancellationToken ct)
        {
            Configuration = configuration;
            StatusChanged?.Invoke(new("connected", "connected", "relay", "relay", 1));
            return Task.CompletedTask;
        }
        public Task RefreshSubscriptionAsync(CallMediaAccess access, CancellationToken ct)
        {
            Refreshes.Add(access);
            return Task.CompletedTask;
        }
        public void SetMuted(bool muted) { }
        public ValueTask DisposeAsync()
        {
            Disposed = true;
            _completion.TrySetResult();
            return ValueTask.CompletedTask;
        }
    }
}
