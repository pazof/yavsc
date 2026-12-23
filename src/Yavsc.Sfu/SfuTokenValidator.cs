using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace Yavsc.Sfu;

public sealed record SfuParticipant(string UserName, string DeviceId, int Slot = 0, bool Video = false);

public sealed class SfuTokenValidator(IOptions<SfuOptions> options)
{
    private readonly byte[] _secret = Encoding.UTF8.GetBytes(options.Value.SharedSecret);

    public bool TryRead(HttpRequest request, string roomId, string requiredScope, out SfuParticipant participant)
    {
        participant = default!;
        var authorization = request.Headers.Authorization.ToString();
        if (!authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            return false;
        var token = authorization["Bearer ".Length..];
        var parts = token.Split('.');
        if (parts.Length != 3 || !HasValidHeader(parts[0]) || !HasValidSignature(parts))
            return false;
        try
        {
            var payloadBytes = Decode(parts[1]);
            using var payload = JsonDocument.Parse(payloadBytes);
            var root = payload.RootElement;
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (root.GetProperty("aud").GetString() != "yavsc-sfu" ||
                root.GetProperty("room").GetString() != roomId ||
                root.GetProperty("scope").GetString() != requiredScope ||
                root.GetProperty("exp").GetInt64() <= now ||
                (root.TryGetProperty("nbf", out var notBefore) && notBefore.GetInt64() > now))
                return false;
            var user = root.GetProperty("sub").GetString();
            var device = root.GetProperty("device").GetString();
            var slot = root.TryGetProperty("slot", out var slotProperty) &&
                slotProperty.TryGetInt32(out var parsedSlot)
                ? parsedSlot
                : 0;
            var video = root.TryGetProperty("video", out var videoProperty) &&
                videoProperty.ValueKind == JsonValueKind.True;
            if (string.IsNullOrWhiteSpace(user) || string.IsNullOrWhiteSpace(device))
                return false;
            if (slot is < 0 or > 15) return false;
            participant = new(user, device, slot, video);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
        catch (KeyNotFoundException)
        {
            return false;
        }
        catch (FormatException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private static bool HasValidHeader(string value)
    {
        try
        {
            using var header = JsonDocument.Parse(Decode(value));
            return header.RootElement.TryGetProperty("alg", out var algorithm) &&
                algorithm.GetString() == "HS256";
        }
        catch (JsonException)
        {
            return false;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private bool HasValidSignature(string[] parts)
    {
        var expected = HMACSHA256.HashData(
            _secret, Encoding.ASCII.GetBytes(parts[0] + "." + parts[1]));
        try
        {
            var supplied = Decode(parts[2]);
            return supplied.Length == expected.Length &&
                CryptographicOperations.FixedTimeEquals(expected, supplied);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static byte[] Decode(string value)
    {
        var normalized = value.Replace('-', '+').Replace('_', '/');
        normalized += (normalized.Length % 4) switch
        {
            2 => "==",
            3 => "=",
            _ => ""
        };
        return Convert.FromBase64String(normalized);
    }
}
