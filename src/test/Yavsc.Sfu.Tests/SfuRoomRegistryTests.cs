using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SIPSorcery.Net;
using SIPSorceryMedia.Abstractions;
using Yavsc.Sfu;

namespace Yavsc.Sfu.Tests;

[Trait("Category", "non-reg")]
public sealed class SfuRoomRegistryTests
{
    [Fact]
    public async Task Publisher_and_subscriber_receive_Opus_audio_answers_and_duplicate_device_is_rejected()
    {
        var registry = new SfuRoomRegistry(
            Options.Create(new SfuOptions
            {
                SharedSecret = "test-only-sfu-secret-which-is-long-enough",
                MaxParticipantsPerRoom = 8
            }),
            NullLogger<SfuRoomRegistry>.Instance);
        var participant = new SfuParticipant("alice", "alice-device");
        using var publisher = CreatePeer(sendOnly: true, audioTracks: 1);
        var publishOffer = publisher.createOffer(new RTCOfferOptions
        {
            X_WaitForIceGatheringToComplete = true
        });
        await publisher.setLocalDescription(publishOffer);

        var published = await registry.PublishAsync(
            "call-1", participant, publishOffer.sdp, TestContext.Current.CancellationToken);
        Assert.Contains("m=audio", published.Answer);

        await Assert.ThrowsAsync<SfuConflictException>(() =>
            registry.PublishAsync(
                "call-1", participant, publishOffer.sdp, TestContext.Current.CancellationToken));

        using var subscriber = CreatePeer(sendOnly: false, audioTracks: 8);
        var subscribeOffer = subscriber.createOffer(new RTCOfferOptions
        {
            X_WaitForIceGatheringToComplete = true
        });
        await subscriber.setLocalDescription(subscribeOffer);
        var subscribed = await registry.SubscribeAsync(
            "call-1", participant, subscribeOffer.sdp, TestContext.Current.CancellationToken);
        Assert.Equal(8, subscribed.Answer.Split("m=audio").Length - 1);
        Assert.Equal(1, registry.ParticipantCount);
        Assert.True(registry.RemovePublisher("call-1", published.Id, participant));
        Assert.False(registry.RemovePublisher("call-1", published.Id, participant));
        Assert.True(registry.RemoveSubscriber("call-1", subscribed.Id, participant));
    }

    private static RTCPeerConnection CreatePeer(bool sendOnly, int audioTracks)
    {
        var peer = new RTCPeerConnection();
        for (var index = 0; index < audioTracks; index++)
            peer.addTrack(new MediaStreamTrack(
                new AudioFormat(AudioCodecsEnum.OPUS, 111 + index, 48000, 2),
                sendOnly ? MediaStreamStatusEnum.SendOnly : MediaStreamStatusEnum.RecvOnly));
        return peer;
    }
}
