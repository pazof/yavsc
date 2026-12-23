using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using Yavsc.Sfu;

namespace Yavsc.Sfu.Tests;

[Trait("Category", "non-reg")]
public sealed class SfuTokenValidatorTests
{
    private const string Secret = "test-only-sfu-secret-which-is-long-enough";

    [Fact]
    public void Valid_token_is_bound_to_room_scope_participant_and_device()
    {
        var validator = Validator();
        var context = new DefaultHttpContext();
        context.Request.Headers.Authorization = "Bearer " + Token(
            room: "call-123", scope: "publish-audio", user: "alice", device: "alice-device",
            expires: DateTimeOffset.UtcNow.AddMinutes(5));

        Assert.True(validator.TryRead(
            context.Request, "call-123", "publish-audio", out var participant));
        Assert.Equal(new SfuParticipant("alice", "alice-device"), participant);
        Assert.False(validator.TryRead(
            context.Request, "other-room", "publish-audio", out _));
        Assert.False(validator.TryRead(
            context.Request, "call-123", "subscribe-audio", out _));
    }

    [Fact]
    public void Expired_or_non_hs256_token_is_rejected()
    {
        var validator = Validator();
        var context = new DefaultHttpContext();
        context.Request.Headers.Authorization = "Bearer " + Token(
            room: "call-123", scope: "publish-audio", user: "alice", device: "alice-device",
            expires: DateTimeOffset.UtcNow.AddSeconds(-1));
        Assert.False(validator.TryRead(
            context.Request, "call-123", "publish-audio", out _));

        context.Request.Headers.Authorization = "Bearer " + Token(
            room: "call-123", scope: "publish-audio", user: "alice", device: "alice-device",
            expires: DateTimeOffset.UtcNow.AddMinutes(5), algorithm: "none");
        Assert.False(validator.TryRead(
            context.Request, "call-123", "publish-audio", out _));
    }

    [Fact]
    public void Video_and_slot_claims_are_preserved()
    {
        var validator = Validator();
        var context = new DefaultHttpContext();
        context.Request.Headers.Authorization = "Bearer " + Token(
            "call-123", "publish-audio", "alice", "alice-device",
            DateTimeOffset.UtcNow.AddMinutes(5), slot: 3, video: true);
        Assert.True(validator.TryRead(
            context.Request, "call-123", "publish-audio", out var participant));
        Assert.Equal(3, participant.Slot);
        Assert.True(participant.Video);
    }

    private static SfuTokenValidator Validator() =>
        new(Options.Create(new SfuOptions { SharedSecret = Secret }));

    private static string Token(
        string room, string scope, string user, string device, DateTimeOffset expires,
        string algorithm = "HS256", int slot = 0, bool video = false)
    {
        var header = Base64Url(JsonSerializer.SerializeToUtf8Bytes(new { alg = algorithm, typ = "JWT" }));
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
            exp = expires.ToUnixTimeSeconds()
        }));
        var input = Encoding.ASCII.GetBytes(header + "." + payload);
        return header + "." + payload + "." + Base64Url(
            HMACSHA256.HashData(Encoding.UTF8.GetBytes(Secret), input));
    }

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
