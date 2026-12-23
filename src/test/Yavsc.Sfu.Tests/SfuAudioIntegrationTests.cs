using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using SIPSorcery.Media;
using SIPSorcery.Net;
using SIPSorceryMedia.Abstractions;
using Yavsc.Sfu;

namespace Yavsc.Sfu.Tests;

[Trait("Category", "non-reg")]
public sealed class SfuAudioIntegrationTests
{
    private const string Secret = "test-only-sfu-secret-which-is-long-enough";

    [Fact]
    public async Task Opus_packet_traverses_whip_and_whep_http_sessions()
    {
        await using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
                builder.UseSetting("Sfu:SharedSecret", Secret));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("http://localhost")
        });
        using var publisher = CreatePeer(sendOnly: true, tracks: 1);
        using var subscriber = CreatePeer(sendOnly: false, tracks: 8);
        using var publishHttp = new WhipWhepClient(client);
        using var subscribeHttp = new WhipWhepClient(client);
        var publisherReady = Connected(publisher);
        var subscriberReady = Connected(subscriber);
        var received = new TaskCompletionSource<RTPPacket>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        subscriber.OnRtpPacketReceived += (_, media, packet) =>
        {
            if (media == SDPMediaTypesEnum.audio)
                received.TrySetResult(packet);
        };
        var room = Guid.NewGuid().ToString("N");
        var publishToken = Token(room, "alice", "alice-device", "publish-audio");
        var subscribeToken = Token(room, "bob", "bob-device", "subscribe-audio");

        await publishHttp.PublishAsync(
            publisher, $"http://localhost/whip/{room}", publishToken,
            TestContext.Current.CancellationToken);
        await subscribeHttp.PublishAsync(
            subscriber, $"http://localhost/whep/{room}", subscribeToken,
            TestContext.Current.CancellationToken);
        await Task.WhenAll(publisherReady, subscriberReady)
            .WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);

        using var encoder = new AudioEncoder(AudioCommonlyUsedFormats.OpusWebRTC);
        var opus = encoder.EncodeAudio(
            new short[960], AudioCommonlyUsedFormats.OpusWebRTC);
        publisher.SendAudio(960, opus);
        var packet = await received.Task.WaitAsync(
            TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);
        Assert.NotEmpty(packet.Payload);
    }

    [Fact]
    public async Task Vp8_packet_traverses_video_whip_and_whep_http_sessions()
    {
        await using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
                builder.UseSetting("Sfu:SharedSecret", Secret));
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("http://localhost")
        });
        using var publisher = CreatePeer(sendOnly: true, tracks: 1, video: true);
        using var subscriber = CreatePeer(sendOnly: false, tracks: 8, video: true);
        using var publishHttp = new WhipWhepClient(client);
        using var subscribeHttp = new WhipWhepClient(client);
        var publisherReady = Connected(publisher);
        var subscriberReady = Connected(subscriber);
        var received = new TaskCompletionSource<RTPPacket>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        subscriber.OnRtpPacketReceived += (_, media, packet) =>
        {
            if (media == SDPMediaTypesEnum.video)
                received.TrySetResult(packet);
        };
        var room = Guid.NewGuid().ToString("N");
        await publishHttp.PublishAsync(
            publisher, $"http://localhost/whip/{room}",
            Token(room, "alice", "alice-device", "publish-audio", 0, true),
            TestContext.Current.CancellationToken);
        await subscribeHttp.PlayAsync(
            subscriber, $"http://localhost/whep/{room}",
            Token(room, "bob", "bob-device", "subscribe-audio", 1, true),
            TestContext.Current.CancellationToken);
        await Task.WhenAll(publisherReady, subscriberReady)
            .WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);
        for (var index = 0; index < 40 && !received.Task.IsCompleted; index++)
        {
            publisher.SendRtpRaw(
                SDPMediaTypesEnum.video, [0x10, 0x20, 0x30],
                (uint)(9000 + index * 3000), 1, 96);
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }
        var packet = await received.Task.WaitAsync(
            TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);
        Assert.Equal(new byte[] { 0x10, 0x20, 0x30 }, packet.Payload);
    }

    private static RTCPeerConnection CreatePeer(bool sendOnly, int tracks, bool video = false)
    {
        var peer = new RTCPeerConnection();
        for (var index = 0; index < tracks; index++)
            peer.addTrack(new MediaStreamTrack(
                AudioCommonlyUsedFormats.OpusWebRTC,
                sendOnly ? MediaStreamStatusEnum.SendOnly : MediaStreamStatusEnum.RecvOnly));
        if (video)
            for (var index = 0; index < tracks; index++)
                peer.addTrack(new MediaStreamTrack(
                    new VideoFormat(VideoCodecsEnum.VP8, 96),
                    sendOnly ? MediaStreamStatusEnum.SendOnly : MediaStreamStatusEnum.RecvOnly));
        return peer;
    }

    private static Task Connected(RTCPeerConnection peer)
    {
        var source = new TaskCompletionSource(
            TaskCreationOptions.RunContinuationsAsynchronously);
        peer.onconnectionstatechange += state =>
        {
            if (state == RTCPeerConnectionState.connected)
                source.TrySetResult();
        };
        return source.Task;
    }

    private static string Token(
        string room, string user, string device, string scope, int slot = 0, bool video = false)
    {
        var header = Base64Url(JsonSerializer.SerializeToUtf8Bytes(
            new { alg = "HS256", typ = "JWT" }));
        var payload = Base64Url(JsonSerializer.SerializeToUtf8Bytes(new
        {
            aud = "yavsc-sfu",
            sub = user,
            device,
            room,
            scope,
            slot,
            video,
            nbf = DateTimeOffset.UtcNow.AddMinutes(-1).ToUnixTimeSeconds(),
            exp = DateTimeOffset.UtcNow.AddMinutes(5).ToUnixTimeSeconds()
        }));
        var unsigned = header + "." + payload;
        return unsigned + "." + Base64Url(HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(Secret), Encoding.ASCII.GetBytes(unsigned)));
    }

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
