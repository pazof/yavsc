using System.Collections.Concurrent;
using System.Net;
using Microsoft.Extensions.Options;
using SIPSorcery.Net;
using SIPSorcery.Sys;
using SIPSorceryMedia.Abstractions;

namespace Yavsc.Sfu;

public sealed record SfuAnswerSession(string Id, string Answer);

public sealed class SfuLimitException : Exception;
public sealed class SfuConflictException : Exception;

public sealed class SfuRoomRegistry(IOptions<SfuOptions> options, ILogger<SfuRoomRegistry> logger)
{
    private readonly ConcurrentDictionary<string, SfuRoom> _rooms = new(StringComparer.Ordinal);
    private readonly SfuOptions _options = options.Value;
    private readonly PortRange _portRange =
        new(options.Value.IcePortStart, options.Value.IcePortEnd, shuffle: true);

    public int RoomCount => _rooms.Count;
    public int ParticipantCount => _rooms.Values.Sum(room => room.PublisherCount);

    public int CloseInactive(TimeSpan timeout)
    {
        var closed = 0;
        foreach (var (roomId, room) in _rooms)
        {
            if (!room.IsInactive(timeout)) continue;
            room.Close();
            if (_rooms.TryRemove(new KeyValuePair<string, SfuRoom>(roomId, room)))
                closed++;
        }
        return closed;
    }

    public async Task<SfuAnswerSession> PublishAsync(
        string roomId, SfuParticipant participant, string offer, CancellationToken cancellationToken)
    {
        CloseInactive(TimeSpan.FromSeconds(_options.SessionTimeoutSeconds));
        if (_rooms.Count >= _options.MaxRooms && !_rooms.ContainsKey(roomId))
            throw new SfuLimitException();
        var room = _rooms.GetOrAdd(roomId, id =>
            new SfuRoom(id, _options.MaxParticipantsPerRoom, CreateConfiguration(), _portRange, logger));
        try
        {
            return await room.PublishAsync(participant, offer, cancellationToken);
        }
        catch
        {
            RemoveIfEmpty(roomId, room);
            throw;
        }
    }

    public async Task<SfuAnswerSession> SubscribeAsync(
        string roomId, SfuParticipant participant, string offer, CancellationToken cancellationToken)
    {
        CloseInactive(TimeSpan.FromSeconds(_options.SessionTimeoutSeconds));
        if (!_rooms.TryGetValue(roomId, out var room))
            throw new SfuLimitException();
        return await room.SubscribeAsync(participant, offer, cancellationToken);
    }

    public bool RemovePublisher(string roomId, string resourceId, SfuParticipant participant)
    {
        if (!_rooms.TryGetValue(roomId, out var room)) return false;
        var removed = room.RemovePublisher(resourceId, participant);
        RemoveIfEmpty(roomId, room);
        return removed;
    }

    public bool RemoveSubscriber(string roomId, string resourceId, SfuParticipant participant) =>
        _rooms.TryGetValue(roomId, out var room) && room.RemoveSubscriber(resourceId, participant);

    private RTCConfiguration CreateConfiguration() => new()
    {
        iceServers = _options.StunUrls
            .Select(url => new RTCIceServer { urls = url })
            .ToList()
    };

    private void RemoveIfEmpty(string roomId, SfuRoom room)
    {
        if (room.IsEmpty)
            _rooms.TryRemove(new KeyValuePair<string, SfuRoom>(roomId, room));
    }
}

internal sealed class SfuRoom(
    string id, int maxParticipants, RTCConfiguration configuration,
    PortRange portRange, ILogger logger)
{
    private readonly object _gate = new();
    private readonly Dictionary<string, PublisherSession> _publishers =
        new(StringComparer.Ordinal);
    private readonly Dictionary<string, SubscriberSession> _subscribers =
        new(StringComparer.Ordinal);
    private DateTimeOffset _lastActivity = DateTimeOffset.UtcNow;

    public int PublisherCount
    {
        get { lock (_gate) return _publishers.Count; }
    }

    public bool IsEmpty
    {
        get
        {
            lock (_gate) return _publishers.Count == 0 && _subscribers.Count == 0;
        }
    }

    public async Task<SfuAnswerSession> PublishAsync(
        SfuParticipant participant, string offer, CancellationToken cancellationToken)
    {
        var pc = CreatePeerConnection();
        pc.addTrack(new MediaStreamTrack(
            new AudioFormat(AudioCodecsEnum.OPUS, 111, 48000, 2,
                "minptime=10;useinbandfec=1"), MediaStreamStatusEnum.RecvOnly));
        if (participant.Video)
            pc.addTrack(new MediaStreamTrack(
                new VideoFormat(VideoCodecsEnum.VP8, 96), MediaStreamStatusEnum.RecvOnly));
        var resourceId = Guid.NewGuid().ToString("N");
        var session = new PublisherSession(resourceId, participant, pc);
        lock (_gate)
        {
            if (_publishers.ContainsKey(participant.UserName) ||
                _publishers.Values.Any(existing => existing.Slot == participant.Slot))
            {
                pc.close();
                throw new SfuConflictException();
            }
            if (_publishers.Count >= maxParticipants)
            {
                pc.close();
                throw new SfuLimitException();
            }
            session.Slot = participant.Slot;
            _publishers.Add(participant.UserName, session);
            _lastActivity = DateTimeOffset.UtcNow;
        }
        pc.OnRtpPacketReceived += (_, media, packet) =>
        {
            if (media == SDPMediaTypesEnum.audio)
                ForwardAudio(session.Slot, participant.UserName, packet);
            else if (media == SDPMediaTypesEnum.video)
                ForwardVideo(session.Slot, participant.UserName, packet);
        };
        pc.onconnectionstatechange += state =>
        {
            if (state is RTCPeerConnectionState.failed or RTCPeerConnectionState.closed)
                RemovePublisher(session.Id, participant);
        };
        try
        {
            var answer = await WhipWhepServer.AnswerAsync(pc, offer, waitForIceGathering: true);
            return new(session.Id, answer);
        }
        catch
        {
            RemovePublisher(session.Id, participant);
            throw;
        }
    }

    public async Task<SfuAnswerSession> SubscribeAsync(
        SfuParticipant participant, string offer, CancellationToken cancellationToken)
    {
        var pc = CreatePeerConnection();
        for (var slot = 0; slot < maxParticipants; slot++)
            pc.addTrack(new MediaStreamTrack(
                new AudioFormat(AudioCodecsEnum.OPUS, 111, 48000, 2,
                    "minptime=10;useinbandfec=1"), MediaStreamStatusEnum.SendOnly));
        if (participant.Video)
            for (var slot = 0; slot < maxParticipants; slot++)
                pc.addTrack(new MediaStreamTrack(
                    new VideoFormat(VideoCodecsEnum.VP8, 96), MediaStreamStatusEnum.SendOnly));
        var resourceId = Guid.NewGuid().ToString("N");
        var session = new SubscriberSession(resourceId, participant, pc);
        lock (_gate)
        {
            if (_subscribers.Values.Any(existing =>
                existing.Participant.UserName == participant.UserName &&
                existing.Participant.DeviceId == participant.DeviceId))
            {
                pc.close();
                throw new SfuConflictException();
            }
            if (_subscribers.Count >= maxParticipants * 2)
            {
                pc.close();
                throw new SfuLimitException();
            }
            _subscribers.Add(resourceId, session);
            _lastActivity = DateTimeOffset.UtcNow;
        }
        pc.onconnectionstatechange += state =>
        {
            if (state is RTCPeerConnectionState.failed or RTCPeerConnectionState.closed)
                RemoveSubscriber(session.Id, participant);
        };
        try
        {
            var answer = await WhipWhepServer.AnswerAsync(pc, offer, waitForIceGathering: true);
            return new(session.Id, answer);
        }
        catch
        {
            RemoveSubscriber(session.Id, participant);
            throw;
        }
    }

    public bool RemovePublisher(string resourceId, SfuParticipant participant)
    {
        PublisherSession? session;
        lock (_gate)
        {
            if (!_publishers.TryGetValue(participant.UserName, out session) ||
                session.Id != resourceId || session.Participant.DeviceId != participant.DeviceId)
                return false;
            _publishers.Remove(participant.UserName);
        }
        session.Peer.close();
        logger.LogInformation("Removed SFU audio publisher from room {RoomId}", id);
        return true;
    }

    public bool RemoveSubscriber(string resourceId, SfuParticipant participant)
    {
        SubscriberSession? session;
        lock (_gate)
        {
            if (!_subscribers.TryGetValue(resourceId, out session) ||
                session.Participant.UserName != participant.UserName ||
                session.Participant.DeviceId != participant.DeviceId)
                return false;
            _subscribers.Remove(resourceId);
        }
        session.Peer.close();
        return true;
    }

    private RTCPeerConnection CreatePeerConnection() =>
        new(configuration, portRange: portRange);

    private void ForwardAudio(int sourceSlot, string sourceUser, RTPPacket packet)
    {
        SubscriberSession[] subscribers;
        lock (_gate)
        {
            subscribers = _subscribers.Values.ToArray();
            _lastActivity = DateTimeOffset.UtcNow;
        }
        foreach (var subscriber in subscribers)
        {
            if (subscriber.Participant.UserName == sourceUser ||
                sourceSlot >= subscriber.Peer.AudioStreamList.Count)
                continue;
            var stream = subscriber.Peer.AudioStreamList[sourceSlot];
            var format = stream.LocalTrack?.Capabilities.FirstOrDefault(
                capability => capability.Rtpmap.StartsWith("OPUS/", StringComparison.OrdinalIgnoreCase));
            if (format is not { } negotiatedFormat)
                continue;
            try
            {
                stream.SendRtpRaw(packet.Payload, packet.Header.Timestamp,
                    packet.Header.MarkerBit, negotiatedFormat.ID);
            }
            catch (InvalidOperationException)
            {
                // The DTLS/SRTP peer is still connecting or has already closed.
            }
        }
    }

    private void ForwardVideo(int sourceSlot, string sourceUser, RTPPacket packet)
    {
        SubscriberSession[] subscribers;
        lock (_gate)
        {
            subscribers = _subscribers.Values.Where(item => item.Participant.Video).ToArray();
            _lastActivity = DateTimeOffset.UtcNow;
        }
        foreach (var subscriber in subscribers)
        {
            if (subscriber.Participant.UserName == sourceUser ||
                sourceSlot >= subscriber.Peer.VideoStreamList.Count)
                continue;
            var stream = subscriber.Peer.VideoStreamList[sourceSlot];
            var format = stream.LocalTrack?.Capabilities.FirstOrDefault(
                capability => capability.Rtpmap.StartsWith("VP8/", StringComparison.OrdinalIgnoreCase));
            if (format is not { } negotiatedFormat)
                continue;
            try
            {
                stream.SendRtpRaw(packet.Payload, packet.Header.Timestamp,
                    packet.Header.MarkerBit, negotiatedFormat.ID);
            }
            catch (InvalidOperationException)
            {
            }
        }
    }

    public bool IsInactive(TimeSpan timeout)
    {
        lock (_gate)
            return DateTimeOffset.UtcNow - _lastActivity > timeout;
    }

    public void Close()
    {
        PublisherSession[] publishers;
        SubscriberSession[] subscribers;
        lock (_gate)
        {
            publishers = _publishers.Values.ToArray();
            subscribers = _subscribers.Values.ToArray();
            _publishers.Clear();
            _subscribers.Clear();
        }
        foreach (var publisher in publishers) publisher.Peer.close();
        foreach (var subscriber in subscribers) subscriber.Peer.close();
    }
}

internal sealed class PublisherSession(string id, SfuParticipant participant, RTCPeerConnection peer)
{
    public string Id { get; } = id;
    public SfuParticipant Participant { get; } = participant;
    public RTCPeerConnection Peer { get; } = peer;
    public int Slot { get; set; }
}

internal sealed class SubscriberSession(string id, SfuParticipant participant, RTCPeerConnection peer)
{
    public string Id { get; } = id;
    public SfuParticipant Participant { get; } = participant;
    public RTCPeerConnection Peer { get; } = peer;
}
