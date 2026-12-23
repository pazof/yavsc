#nullable enable

namespace Yavsc.Abstract.Chat.Calls;

public static class CallHubMethods
{
    public const string SetContactPreferences = "SetContactPreferences";
    public const string Invite = "InviteCall";
    public const string InviteAudio = "InviteAudioCall";
    public const string InviteLan = "InviteLanCall";
    public const string InviteLanAudio = "InviteLanAudioCall";
    public const string InviteGroup = "InviteGroupCall";
    public const string InviteGroupAudio = "InviteGroupAudioCall";
    public const string Accept = "AcceptCall";
    public const string Decline = "DeclineCall";
    public const string GetGroupMediaAccess = "GetGroupCallMediaAccess";
    public const string End = "EndCall";
    public const string Signal = "SendCallSignal";
    public const string Invitation = "CallInvitation";
    public const string Accepted = "CallAccepted";
    public const string ParticipantChanged = "CallParticipantChanged";
    public const string Ended = "CallEnded";
    public const string SignalReceived = "CallSignal";
}

public sealed record ContactPreferences(bool AllowAudioCalls, bool AllowVideoCalls, bool AllowPrivateMessages,
    bool SupportsAudioOnly = false, bool SupportsLanAudioOnly = false,
    bool SupportsGroupAudio = false, bool SupportsGroupVideo = false);

public enum CallDisplayMode
{
    AudioVideo,
    AudioOnly
}

public enum CallParticipantRole
{
    Host,
    Invitee
}

public enum CallParticipantState
{
    Invited,
    Accepted,
    Declined,
    Left
}

public sealed record CallParticipant(
    string UserName,
    CallParticipantRole Role,
    CallParticipantState State,
    int Slot = 0);

public sealed record CallSession(
    Guid Id, string RoomName, string Caller, string Callee, bool RelayOnly,
    DateTimeOffset ExpiresAt, string Transport = CallTransports.WebRtc,
    CallDisplayMode DisplayMode = CallDisplayMode.AudioVideo)
{
    public CallParticipant[] Participants { get; init; } =
    [
        new(Caller, CallParticipantRole.Host, CallParticipantState.Accepted, 0),
        new(Callee, CallParticipantRole.Invitee, CallParticipantState.Invited, 1)
    ];

    public bool IsGroup => Participants.Length > 2 || Transport == CallTransports.Sfu;

    public bool Equals(CallSession? other) =>
        other is not null &&
        Id == other.Id &&
        RoomName == other.RoomName &&
        Caller == other.Caller &&
        Callee == other.Callee &&
        RelayOnly == other.RelayOnly &&
        ExpiresAt == other.ExpiresAt &&
        Transport == other.Transport &&
        DisplayMode == other.DisplayMode &&
        Participants.SequenceEqual(other.Participants);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Id);
        hash.Add(RoomName);
        hash.Add(Caller);
        hash.Add(Callee);
        hash.Add(RelayOnly);
        hash.Add(ExpiresAt);
        hash.Add(Transport);
        hash.Add(DisplayMode);
        foreach (var participant in Participants)
            hash.Add(participant);
        return hash.ToHashCode();
    }
}

public static class CallTransports
{
    public const string WebRtc = "webrtc";
    public const string LanSrtp = "lan-srtp";
    public const string Sfu = "sfu";
}

public sealed record CallIceServer(string[] Urls, string? Username = null, string? Credential = null);

public sealed record CallAccepted(
    CallSession Session,
    CallIceServer[] IceServers,
    CallMediaAccess? MediaAccess = null);

public sealed record CallParticipantChanged(Guid CallId, CallParticipant Participant, CallSession Session);

public sealed record CallEnded(Guid CallId, string Reason);

public sealed record CallMediaAccess(
    string ServiceUrl,
    string WhipUrl,
    string WhepUrl,
    string PublishToken,
    string SubscribeToken,
    DateTimeOffset ExpiresAt,
    CallIceServer[] IceServers,
    int Slot = 0);

public sealed record CallSignal(
    string Kind, string? Sdp = null, string? Candidate = null,
    string? SdpMid = null, int? SdpMLineIndex = null, LanCallEndpoint? Endpoint = null);

public sealed record LanCallEndpoint(string Address, int Port, string Key, string Salt)
{
    public override string ToString() => "SRTP endpoint (credentials redacted)";

    public bool IsValid() =>
        LanCallNetwork.IsUnicastAddress(Address) && Port is >= 1024 and <= 65534 && Port % 2 == 0 &&
        Key is { Length: 32 } && Key.All(Uri.IsHexDigit) &&
        Salt is { Length: 28 } && Salt.All(Uri.IsHexDigit);
}

public static class LanCallNetwork
{
    public static bool IsUnicastAddress(string address)
    {
        if (IsUnicastIPv4(address)) return true;
        if (!System.Net.IPAddress.TryParse(address, out var ip) ||
            ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetworkV6 ||
            ip.ToString() != address || ip.ScopeId != 0 || ip.IsIPv4MappedToIPv6)
            return false;
        var bytes = ip.GetAddressBytes();
        return ip.Equals(System.Net.IPAddress.IPv6Loopback)
            || (bytes[0] & 0xe0) == 0x20
            || (bytes[0] & 0xfe) == 0xfc;
    }

    public static bool IsUnicastIPv4(string address)
    {
        if (!System.Net.IPAddress.TryParse(address, out var ip) ||
            ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork || ip.ToString() != address)
            return false;
        var bytes = ip.GetAddressBytes();
        return bytes[0] is > 0 and < 224
            && !(bytes[0] == 169 && bytes[1] == 254);
    }

    public static bool IsPrivateIPv4(string address)
    {
        if (!System.Net.IPAddress.TryParse(address, out var ip) ||
            ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork ||
            ip.ToString() != address)
            return false;
        var bytes = ip.GetAddressBytes();
        return bytes[0] == 10 || bytes[0] == 127 ||
            (bytes[0] == 172 && bytes[1] is >= 16 and <= 31) ||
            (bytes[0] == 192 && bytes[1] == 168);
    }
}
