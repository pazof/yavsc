#nullable enable

using System.Security.Cryptography;
using System.Text;
using System.Collections.Concurrent;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Yavsc.Abstract.Chat.Calls;
using Yavsc.Server.Hubs;
using Yavsc.Settings;

namespace Yavsc.Services;

public sealed class CallSignalingService(
    IHubContext<ChatHub> hub,
    IOptions<AudioVideoCallOptions> options,
    TimeProvider clock,
    ILogger<CallSignalingService> logger) : BackgroundService
{
    private sealed class PendingCall(CallSession session, string callerConnection, string[] calleeConnections)
    {
        public CallSession Session { get; set; } = session;
        public string CallerConnection { get; } = callerConnection;
        public HashSet<string> CalleeConnections { get; } = [.. calleeConnections];
        public string? AcceptedConnection { get; set; }
        public bool Offered { get; set; }
        public bool Answered { get; set; }
        public int CandidateCount { get; set; }
        public HashSet<string> EndpointConnections { get; } = [];
        public string[] Connections => [CallerConnection, .. CalleeConnections];
    }

    private sealed class GroupParticipant
    {
        public GroupParticipant(
            string userName, CallParticipantRole role, string[] connections, int slot)
        {
            UserName = userName;
            Role = role;
            Slot = slot;
            Connections = [.. connections];
            AcceptedConnection = role == CallParticipantRole.Host ? connections.Single() : null;
            State = role == CallParticipantRole.Host
                ? CallParticipantState.Accepted
                : CallParticipantState.Invited;
        }

        public string UserName { get; }
        public CallParticipantRole Role { get; }
        public int Slot { get; }
        public HashSet<string> Connections { get; }
        public string? AcceptedConnection { get; set; }
        public CallParticipantState State { get; set; }
        public CallParticipant Contract => new(UserName, Role, State, Slot);
    }

    private sealed class PendingGroupCall(CallSession session, GroupParticipant[] participants)
    {
        public CallSession Session { get; set; } = session;
        public Dictionary<string, GroupParticipant> Participants { get; } =
            participants.ToDictionary(p => p.UserName, StringComparer.Ordinal);

        public string[] Connections => Participants.Values
            .SelectMany(p => p.AcceptedConnection is { } accepted
                ? [accepted]
                : p.Connections.ToArray())
            .Distinct()
            .ToArray();
    }

    private readonly SemaphoreSlim _gate = new(1);
    private readonly Dictionary<Guid, PendingCall> _calls = [];
    private readonly Dictionary<Guid, PendingGroupCall> _groupCalls = [];
    private readonly ConcurrentDictionary<string, ContactPreferences> _contactPreferences = new();
    private readonly AudioVideoCallOptions _options = options.Value;

    public async Task SetContactPreferencesAsync(string connection, ContactPreferences preferences)
    {
        await _gate.WaitAsync();
        try
        {
            _contactPreferences[connection] = preferences;
            foreach (var call in _calls.Values.Where(c => !AllowsCallMode(connection, c.Session.DisplayMode, c.Session.Transport)).ToArray())
            {
                if (call.CallerConnection == connection || call.AcceptedConnection == connection)
                    await FinishCoreAsync(call, "contact-preference-changed");
                else if (call.AcceptedConnection == null && call.CalleeConnections.Remove(connection))
                {
                    await hub.Clients.Client(connection).SendAsync(
                        CallHubMethods.Ended, new CallEnded(call.Session.Id, "contact-preference-changed"));
                    if (call.CalleeConnections.Count == 0)
                        await FinishCoreAsync(call, "contact-preference-changed");
                }
            }
            foreach (var call in _groupCalls.Values.ToArray())
            {
                var participant = call.Participants.Values.FirstOrDefault(p =>
                    p.AcceptedConnection == connection || (p.AcceptedConnection == null && p.Connections.Contains(connection)));
                if (participant is null ||
                    AllowsCallMode(connection, call.Session.DisplayMode, CallTransports.Sfu))
                    continue;
                if (participant.AcceptedConnection is null &&
                    participant.State == CallParticipantState.Invited &&
                    participant.Connections.Remove(connection) && participant.Connections.Count > 0)
                {
                    await hub.Clients.Client(connection).SendAsync(
                        CallHubMethods.Ended,
                        new CallEnded(call.Session.Id, "contact-preference-changed"));
                    continue;
                }
                await ChangeGroupParticipantAsync(call, participant, CallParticipantState.Left,
                    participant.Role == CallParticipantRole.Host ? "contact-preference-changed" : "left");
            }
        }
        finally { _gate.Release(); }
    }

    public ContactPreferences? GetContactPreferences(string connection) =>
        _contactPreferences.TryGetValue(connection, out var preferences) ? preferences : null;

    private bool AllowsCallMode(string connection, CallDisplayMode mode, string transport) => mode switch
    {
        CallDisplayMode.AudioVideo when transport == CallTransports.Sfu =>
            GetContactPreferences(connection) is
            {
                AllowAudioCalls: true,
                AllowVideoCalls: true,
                SupportsGroupAudio: true,
                SupportsGroupVideo: true
            },
        CallDisplayMode.AudioVideo => GetContactPreferences(connection)?.AllowVideoCalls != false,
        CallDisplayMode.AudioOnly when transport == CallTransports.Sfu => GetContactPreferences(connection) is
            { AllowAudioCalls: true, SupportsGroupAudio: true },
        CallDisplayMode.AudioOnly when transport == CallTransports.LanSrtp => GetContactPreferences(connection) is
            { AllowAudioCalls: true, SupportsLanAudioOnly: true },
        CallDisplayMode.AudioOnly => GetContactPreferences(connection) is
            { AllowAudioCalls: true, SupportsAudioOnly: true },
        _ => false
    };

    public async Task SendPrivateMessageAsync(
        string senderConnection, string sender, string[] recipients, string message)
    {
        await _gate.WaitAsync();
        try
        {
            if (GetContactPreferences(senderConnection)?.AllowPrivateMessages == false)
                throw new HubException("Private messages are disabled on this connection.");
            var allowed = recipients.Where(id =>
                GetContactPreferences(id)?.AllowPrivateMessages != false).ToArray();
            if (allowed.Length == 0)
                throw new HubException("The participant has no device accepting private messages.");
            await hub.Clients.Clients(allowed).SendAsync("addPV", sender, message);
        }
        finally { _gate.Release(); }
    }

    public async Task<CallSession> InviteAsync(
        string room, string caller, string callee, string callerConnection,
        string[] calleeConnections, bool relayOnly, string transport = CallTransports.WebRtc,
        CallDisplayMode displayMode = CallDisplayMode.AudioVideo)
    {
        EnsureEnabled();
        if (caller == callee || calleeConnections.Length == 0 ||
            calleeConnections.Contains(callerConnection))
            throw new HubException("Call participants are unavailable.");
        ValidateTransport(transport, relayOnly);
        if (displayMode is not (CallDisplayMode.AudioVideo or CallDisplayMode.AudioOnly))
            throw new HubException("Unknown call mode.");
        await _gate.WaitAsync();
        try
        {
            await ExpireCoreAsync();
            if (!AllowsCallMode(callerConnection, displayMode, transport))
                throw new HubException("This call mode is unavailable on the calling connection.");
            calleeConnections = calleeConnections
                .Where(connection => AllowsCallMode(connection, displayMode, transport)).ToArray();
            if (calleeConnections.Length == 0)
                throw new HubException("The participant has no device accepting this call mode.");
            if (_calls.Count >= 128 || _calls.Values.Any(c =>
                c.Session.Caller == caller || c.Session.Callee == caller ||
                c.Session.Caller == callee || c.Session.Callee == callee))
                throw new HubException("A participant is already in a call.");
            var session = new CallSession(Guid.NewGuid(), room, caller, callee, relayOnly,
                clock.GetUtcNow().AddSeconds(45), transport, displayMode);
            var call = new PendingCall(session, callerConnection, calleeConnections);
            _calls.Add(session.Id, call);
            try
            {
                await hub.Clients.Clients(calleeConnections).SendAsync(CallHubMethods.Invitation, session);
            }
            catch
            {
                _calls.Remove(session.Id);
                logger.LogWarning("Could not deliver call invitation {CallId}", session.Id);
                throw;
            }
            return session;
        }
        finally { _gate.Release(); }
    }

    public async Task<CallSession> InviteGroupAsync(
        string room, string caller, string callerConnection,
        IReadOnlyDictionary<string, string[]> invitees, bool relayOnly,
        CallDisplayMode displayMode = CallDisplayMode.AudioVideo)
    {
        EnsureEnabled();
        if (!_options.EnableGroupCalls)
            throw new HubException("Group calls are not enabled on this server.");
        if (string.IsNullOrWhiteSpace(_options.SfuServiceUrl) ||
            !Uri.TryCreate(_options.SfuServiceUrl, UriKind.Absolute, out var serviceUri) ||
            serviceUri.Scheme != Uri.UriSchemeHttps ||
            _options.SfuSharedSecret is not { Length: >= 32 } ||
            _options.SfuAccessLifetimeMinutes is <= 0 or > 30)
            throw new HubException("The group media service is unavailable.");
        if (displayMode is not (CallDisplayMode.AudioOnly or CallDisplayMode.AudioVideo) ||
            invitees.Count < 2 || invitees.ContainsKey(caller) ||
            invitees.Keys.Any(string.IsNullOrWhiteSpace) ||
            invitees.Values.Any(connections => connections.Length == 0) ||
            invitees.Count + 1 > _options.MaxGroupParticipants)
            throw new HubException("Invalid group call participants.");
        if (relayOnly)
            ValidateIceConfiguration(true);
        await _gate.WaitAsync();
        try
        {
            await ExpireCoreAsync();
            if (!AllowsCallMode(callerConnection, displayMode, CallTransports.Sfu))
                throw new HubException("This call mode is unavailable on the calling connection.");
            var filtered = invitees
                .Select(pair => new
                {
                    User = pair.Key,
                    Connections = pair.Value.Where(connection =>
                        AllowsCallMode(connection, displayMode, CallTransports.Sfu)).Distinct().ToArray()
                })
                .ToArray();
            if (filtered.Any(item => item.Connections.Length == 0))
                throw new HubException("A participant has no device accepting this call mode.");
            var users = new[] { caller }.Concat(filtered.Select(item => item.User));
            if (_calls.Count + _groupCalls.Count >= 128 ||
                _calls.Values.Any(call => users.Contains(call.Session.Caller) || users.Contains(call.Session.Callee)) ||
                _groupCalls.Values.Any(call => call.Participants.Keys.Intersect(users).Any()))
                throw new HubException("A participant is already in a call.");
            var expiresAt = clock.GetUtcNow().AddSeconds(45);
            var participants = new[] { new GroupParticipant(
                    caller, CallParticipantRole.Host, [callerConnection], 0) }
                .Concat(filtered.Select((item, index) =>
                    new GroupParticipant(
                        item.User, CallParticipantRole.Invitee, item.Connections, index + 1)))
                .ToArray();
            var session = new CallSession(Guid.NewGuid(), room, caller, filtered[0].User, relayOnly,
                expiresAt, CallTransports.Sfu, displayMode)
            {
                Participants = participants.Select(p => p.Contract).ToArray()
            };
            var call = new PendingGroupCall(session, participants);
            _groupCalls.Add(session.Id, call);
            try
            {
                await hub.Clients.Clients(filtered.SelectMany(item => item.Connections).Distinct().ToArray())
                    .SendAsync(CallHubMethods.Invitation, session);
            }
            catch
            {
                _groupCalls.Remove(session.Id);
                logger.LogWarning("Could not deliver group call invitation {CallId}", session.Id);
                throw;
            }
            return session;
        }
        finally { _gate.Release(); }
    }

    public async Task AcceptAsync(Guid id, string user, string connection, bool relayOnly)
    {
        EnsureEnabled();
        await _gate.WaitAsync();
        try
        {
            await ExpireCoreAsync();
            if (_groupCalls.TryGetValue(id, out var groupCall))
            {
                await AcceptGroupAsync(groupCall, user, connection, relayOnly);
                return;
            }
            var call = Find(id);
            if (call.Session.Callee != user || !call.CalleeConnections.Contains(connection))
                throw new HubException("Only an invited device can accept this call.");
            if (call.AcceptedConnection != null)
                throw new HubException("This call was already accepted.");
            var requireRelay = call.Session.RelayOnly || relayOnly;
            ValidateTransport(call.Session.Transport, requireRelay);
            call.AcceptedConnection = connection;
            call.Session = call.Session with
            {
                RelayOnly = requireRelay,
                ExpiresAt = clock.GetUtcNow().AddHours(1),
                Participants =
                [
                    new(call.Session.Caller, CallParticipantRole.Host, CallParticipantState.Accepted),
                    new(call.Session.Callee, CallParticipantRole.Invitee, CallParticipantState.Accepted)
                ]
            };
            var otherDevices = call.CalleeConnections.Where(c => c != connection).ToArray();
            call.CalleeConnections.IntersectWith([connection]);
            var accepted = new CallAccepted(call.Session, call.Session.Transport == CallTransports.LanSrtp
                ? [] : CreateIceServers(call.Session));
            try
            {
                if (otherDevices.Length > 0)
                    await hub.Clients.Clients(otherDevices).SendAsync(
                        CallHubMethods.Ended, new CallEnded(id, "answered-elsewhere"));
                await hub.Clients.Clients([call.CallerConnection, connection])
                    .SendAsync(CallHubMethods.Accepted, accepted);
            }
            catch
            {
                await FinishCoreAsync(call, "delivery-failed");
                throw;
            }
        }
        finally { _gate.Release(); }
    }

    public async Task SignalAsync(Guid id, string user, string connection, CallSignal signal)
    {
        EnsureEnabled();
        await _gate.WaitAsync();
        try
        {
            await ExpireCoreAsync();
            if (_groupCalls.ContainsKey(id))
                throw new HubException("SFU media signaling is not available in this version.");
            var call = Find(id);
            var caller = call.CallerConnection == connection && call.Session.Caller == user;
            var callee = call.AcceptedConnection == connection && call.Session.Callee == user;
            if ((!caller && !callee) || call.AcceptedConnection == null)
                throw new HubException("Media signaling requires acceptance on this device.");
            if (call.Session.Transport == CallTransports.LanSrtp)
            {
                ValidateTransport(call.Session.Transport, call.Session.RelayOnly);
                if (signal is null || signal.Kind != "rtp-endpoint" || signal.Endpoint?.IsValid() != true ||
                    signal.Sdp != null || signal.Candidate != null || signal.SdpMid != null ||
                    signal.SdpMLineIndex != null || call.EndpointConnections.Contains(connection))
                    throw new HubException("A LAN call requires one valid SRTP endpoint per accepted device.");
                var endpointTarget = caller ? call.AcceptedConnection : call.CallerConnection;
                await hub.Clients.Client(endpointTarget).SendAsync(CallHubMethods.SignalReceived, id, signal);
                call.EndpointConnections.Add(connection);
                return;
            }
            CallSignalValidator.Validate(signal, call.Session.RelayOnly);
            switch (signal.Kind)
            {
                case "offer":
                    if (!caller || call.Offered)
                        throw new HubException("Only the caller can send the initial offer once.");
                    break;
                case "answer":
                    if (!callee || !call.Offered || call.Answered)
                        throw new HubException("An answer requires the initial offer.");
                    break;
                case "candidate":
                    if ((caller && !call.Offered) || (callee && !call.Answered) || call.CandidateCount >= 256)
                        throw new HubException("ICE candidate is out of sequence or exceeds the call limit.");
                    break;
            }
            var target = caller ? call.AcceptedConnection : call.CallerConnection;
            await hub.Clients.Client(target).SendAsync(CallHubMethods.SignalReceived, id, signal);
            if (signal.Kind == "offer") call.Offered = true;
            if (signal.Kind == "answer") call.Answered = true;
            if (signal.Kind == "candidate") call.CandidateCount++;
        }
        finally { _gate.Release(); }
    }

    public async Task EndAsync(Guid id, string user, string connection)
    {
        await _gate.WaitAsync();
        try
        {
            if (_groupCalls.TryGetValue(id, out var groupCall))
            {
                if (!groupCall.Participants.TryGetValue(user, out var participant) ||
                    (participant.AcceptedConnection != connection &&
                     (participant.AcceptedConnection != null || !participant.Connections.Contains(connection))))
                    throw new HubException("This device does not participate in the call.");
                await ChangeGroupParticipantAsync(groupCall, participant,
                    CallParticipantState.Declined, participant.Role == CallParticipantRole.Host ? "hangup" : "left");
                return;
            }
            var call = Find(id);
            if (!(call.Session.Caller == user && call.CallerConnection == connection) &&
                !(call.Session.Callee == user && (call.AcceptedConnection == connection ||
                    (call.AcceptedConnection == null && call.CalleeConnections.Contains(connection)))))
                throw new HubException("This device does not participate in the call.");
            await FinishCoreAsync(call, call.AcceptedConnection == null ? "cancelled-or-declined" : "hangup");
        }
        finally { _gate.Release(); }
    }

    public async Task<CallSession> GetSessionAsync(Guid id, string user, string connection)
    {
        EnsureEnabled();
        await _gate.WaitAsync();
        try
        {
            await ExpireCoreAsync();
            if (_groupCalls.TryGetValue(id, out var groupCall))
            {
                if (!groupCall.Participants.TryGetValue(user, out var participant) ||
                    (participant.AcceptedConnection != connection &&
                     (participant.AcceptedConnection != null || !participant.Connections.Contains(connection))))
                    throw new HubException("This device does not participate in the call.");
                return groupCall.Session;
            }
            var call = Find(id);
            if (!(call.Session.Caller == user && call.CallerConnection == connection) &&
                !(call.Session.Callee == user && call.CalleeConnections.Contains(connection)))
                throw new HubException("This device does not participate in the call.");
            return call.Session;
        }
        finally { _gate.Release(); }
    }

    public async Task<CallMediaAccess> GetGroupMediaAccessAsync(
        Guid id, string user, string connection)
    {
        EnsureEnabled();
        await _gate.WaitAsync();
        try
        {
            await ExpireCoreAsync();
            if (!_groupCalls.TryGetValue(id, out var call) ||
                !call.Participants.TryGetValue(user, out var participant) ||
                participant.State != CallParticipantState.Accepted ||
                participant.AcceptedConnection != connection)
                throw new HubException("Only an accepted group participant can obtain media access.");
            var now = clock.GetUtcNow();
            var expiresAt = call.Session.ExpiresAt < now.AddMinutes(_options.SfuAccessLifetimeMinutes)
                ? call.Session.ExpiresAt
                : now.AddMinutes(_options.SfuAccessLifetimeMinutes);
            if (expiresAt <= now || _options.SfuServiceUrl is null || _options.SfuSharedSecret is null)
                throw new HubException("The group media service is unavailable.");
            var room = id.ToString("N");
            var baseUrl = _options.SfuServiceUrl.TrimEnd('/');
            return new CallMediaAccess(
                baseUrl,
                baseUrl + "/whip/" + Uri.EscapeDataString(room),
                baseUrl + "/whep/" + Uri.EscapeDataString(room),
                CreateSfuToken(call, room, participant, "publish-audio", now, expiresAt),
                CreateSfuToken(call, room, participant, "subscribe-audio", now, expiresAt),
                expiresAt,
                CreateIceServers(call.Session),
                participant.Slot);
        }
        finally { _gate.Release(); }
    }

    public async Task EndForUserAsync(string user, string reason, string? room = null)
    {
        await _gate.WaitAsync();
        try
        {
            foreach (var call in _calls.Values.Where(c =>
                (c.Session.Caller == user || c.Session.Callee == user) &&
                (room == null || c.Session.RoomName == room)).ToArray())
                await FinishCoreAsync(call, reason);
            foreach (var call in _groupCalls.Values.Where(c =>
                c.Participants.ContainsKey(user) &&
                (room == null || c.Session.RoomName == room)).ToArray())
                if (call.Participants.TryGetValue(user, out var participant))
                    await ChangeGroupParticipantAsync(call, participant, CallParticipantState.Left, reason);
        }
        finally { _gate.Release(); }
    }

    public async Task DisconnectAsync(string connection)
    {
        await _gate.WaitAsync();
        try
        {
            _contactPreferences.TryRemove(connection, out _);
            foreach (var call in _calls.Values.ToArray())
            {
                if (call.CallerConnection == connection || call.AcceptedConnection == connection)
                    await FinishCoreAsync(call, "disconnected");
                else if (call.CalleeConnections.Remove(connection) && call.CalleeConnections.Count == 0)
                    await FinishCoreAsync(call, "disconnected");
            }
            foreach (var call in _groupCalls.Values.ToArray())
            {
                var participant = call.Participants.Values.FirstOrDefault(p =>
                    p.AcceptedConnection == connection || p.Connections.Contains(connection));
                if (participant is null)
                    continue;
                if (participant.AcceptedConnection == connection ||
                    participant.Role == CallParticipantRole.Host ||
                    (participant.Connections.Remove(connection) && participant.Connections.Count == 0))
                    await ChangeGroupParticipantAsync(call, participant, CallParticipantState.Left, "disconnected");
            }
        }
        finally { _gate.Release(); }
    }

    public async Task ExpireAsync()
    {
        await _gate.WaitAsync();
        try { await ExpireCoreAsync(); }
        finally { _gate.Release(); }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5), clock);
        while (await timer.WaitForNextTickAsync(stoppingToken))
            await ExpireAsync();
    }

    private PendingCall Find(Guid id) => _calls.TryGetValue(id, out var call)
        ? call : throw new HubException("Call not found or expired.");

    private async Task ExpireCoreAsync()
    {
        foreach (var call in _calls.Values.Where(c => c.Session.ExpiresAt <= clock.GetUtcNow()).ToArray())
            await FinishCoreAsync(call, "expired");
        foreach (var call in _groupCalls.Values.Where(c => c.Session.ExpiresAt <= clock.GetUtcNow()).ToArray())
            await FinishGroupCoreAsync(call, "expired");
    }

    private async Task FinishCoreAsync(PendingCall call, string reason)
    {
        _calls.Remove(call.Session.Id);
        await hub.Clients.Clients(call.Connections)
            .SendAsync(CallHubMethods.Ended, new CallEnded(call.Session.Id, reason));
    }

    private async Task AcceptGroupAsync(PendingGroupCall call, string user, string connection, bool relayOnly)
    {
        if (!call.Participants.TryGetValue(user, out var participant) ||
            participant.Role != CallParticipantRole.Invitee ||
            participant.State != CallParticipantState.Invited ||
            !participant.Connections.Contains(connection))
            throw new HubException("Only an invited device can accept this call.");
        if (relayOnly || call.Session.RelayOnly)
            ValidateIceConfiguration(true);
        var otherDevices = participant.Connections.Where(id => id != connection).ToArray();
        participant.AcceptedConnection = connection;
        participant.State = CallParticipantState.Accepted;
        participant.Connections.IntersectWith([connection]);
        call.Session = call.Session with
        {
            RelayOnly = call.Session.RelayOnly || relayOnly,
            ExpiresAt = clock.GetUtcNow().AddHours(1),
            Participants = call.Participants.Values.Select(p => p.Contract).ToArray()
        };
        var changed = new CallParticipantChanged(call.Session.Id, participant.Contract, call.Session);
        var acceptedTargets = call.Participants.Values
            .Where(p => p.State == CallParticipantState.Accepted)
            .Select(p => p.AcceptedConnection)
            .OfType<string>()
            .ToArray();
        if (otherDevices.Length > 0)
            await hub.Clients.Clients(otherDevices)
                .SendAsync(CallHubMethods.Ended, new CallEnded(call.Session.Id, "answered-elsewhere"));
        await hub.Clients.Clients(acceptedTargets)
            .SendAsync(CallHubMethods.ParticipantChanged, changed);
        await hub.Clients.Client(connection)
            .SendAsync(CallHubMethods.Accepted, new CallAccepted(call.Session, []));
    }

    private async Task ChangeGroupParticipantAsync(
        PendingGroupCall call, GroupParticipant participant, CallParticipantState state, string reason)
    {
        participant.State = state;
        participant.AcceptedConnection = null;
        call.Session = call.Session with
        {
            Participants = call.Participants.Values.Select(p => p.Contract).ToArray()
        };
        var active = call.Participants.Values.Where(p =>
            p.State == CallParticipantState.Accepted && p.AcceptedConnection is not null).ToArray();
        var pendingOrActiveInvitees = call.Participants.Values.Any(p =>
            p.Role == CallParticipantRole.Invitee &&
            (p.State == CallParticipantState.Invited ||
             (p.State == CallParticipantState.Accepted && p.AcceptedConnection is not null)));
        var ended = participant.Role == CallParticipantRole.Host ||
                    active.Length < 2 && !pendingOrActiveInvitees;
        if (ended)
        {
            await FinishGroupCoreAsync(call, reason);
            return;
        }
        var changed = new CallParticipantChanged(call.Session.Id, participant.Contract, call.Session);
        await hub.Clients.Clients(active.Select(p => p.AcceptedConnection!).ToArray())
            .SendAsync(CallHubMethods.ParticipantChanged, changed);
        await hub.Clients.Clients(participant.Connections.ToArray())
            .SendAsync(CallHubMethods.Ended, new CallEnded(call.Session.Id, reason));
    }

    private async Task FinishGroupCoreAsync(PendingGroupCall call, string reason)
    {
        _groupCalls.Remove(call.Session.Id);
        var connections = call.Connections;
        if (connections.Length > 0)
            await hub.Clients.Clients(connections)
                .SendAsync(CallHubMethods.Ended, new CallEnded(call.Session.Id, reason));
    }

    private void EnsureEnabled()
    {
        if (!_options.Enabled)
            throw new HubException("Audio/video calls are not enabled on this server.");
    }

    private void ValidateIceConfiguration(bool relayOnly)
    {
        if (_options.StunUrls.Any(url => !ValidUrl(url, "stun", "stuns")) ||
            _options.TurnUrls.Any(url => !ValidUrl(url, "turn", "turns")) ||
            (_options.TurnUrls.Length > 0 && string.IsNullOrWhiteSpace(_options.TurnSharedSecret)) ||
            (relayOnly && _options.TurnUrls.Length == 0))
            throw new HubException("ICE/TURN configuration is unavailable. No direct fallback is allowed.");
    }

    private void ValidateTransport(string transport, bool relayOnly)
    {
        if (transport == CallTransports.LanSrtp)
        {
            if (!_options.EnableLanCalls || relayOnly)
                throw new HubException("LAN calls must be enabled and cannot hide participant IP addresses.");
        }
        else if (transport == CallTransports.WebRtc)
            ValidateIceConfiguration(relayOnly);
        else
            throw new HubException("Unsupported call transport.");
    }

    private static bool ValidUrl(string url, params string[] schemes)
    {
        if (string.IsNullOrWhiteSpace(url) || url.Length > 512 || url.Any(char.IsWhiteSpace))
            return false;
        var separator = url.IndexOf(':');
        if (separator <= 0 || !schemes.Contains(url[..separator]))
            return false;
        var endpoint = url[(separator + 1)..];
        if (endpoint.Contains('/') || !Uri.TryCreate("http://" + endpoint, UriKind.Absolute, out var uri) ||
            string.IsNullOrWhiteSpace(uri.Host) || uri.Port <= 0 ||
            uri.UserInfo.Length > 0 || uri.Fragment.Length > 0)
            return false;
        return uri.Query.Length == 0 || (url.StartsWith("turn", StringComparison.Ordinal) &&
            uri.Query is "?transport=udp" or "?transport=tcp");
    }

    private CallIceServer[] CreateIceServers(CallSession session)
    {
        List<CallIceServer> result = [];
        if (!session.RelayOnly && _options.StunUrls.Length > 0)
            result.Add(new CallIceServer(_options.StunUrls));
        if (_options.TurnUrls.Length > 0)
        {
            var username = $"{session.ExpiresAt.AddMinutes(5).ToUnixTimeSeconds()}:{Guid.NewGuid():N}";
            var credential = Convert.ToBase64String(HMACSHA1.HashData(
                Encoding.UTF8.GetBytes(_options.TurnSharedSecret!), Encoding.UTF8.GetBytes(username)));
            result.Add(new CallIceServer(_options.TurnUrls, username, credential));
        }
        return result.ToArray();
    }

    private string CreateSfuToken(
        PendingGroupCall call, string room, GroupParticipant participant, string scope,
        DateTimeOffset now, DateTimeOffset expiresAt)
    {
        var slot = participant.Slot;
        var video = call.Session.DisplayMode == CallDisplayMode.AudioVideo;
        var header = Base64Url(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(
            new { alg = "HS256", typ = "JWT" }));
        var payload = Base64Url(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new
        {
            aud = "yavsc-sfu",
            sub = participant.UserName,
            device = participant.AcceptedConnection,
            room,
            scope,
            slot,
            video,
            nbf = now.AddSeconds(-30).ToUnixTimeSeconds(),
            exp = expiresAt.ToUnixTimeSeconds(),
            jti = Guid.NewGuid().ToString("N")
        }));
        var signingInput = $"{header}.{payload}";
        var signature = HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(_options.SfuSharedSecret!),
            Encoding.ASCII.GetBytes(signingInput));
        return signingInput + "." + Base64Url(signature);
    }

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
