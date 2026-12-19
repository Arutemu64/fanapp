using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace FanFan.Api.Features.Schedule;

/// <summary>
/// Verifies Standard Webhooks v1 HMAC-SHA256 signatures with integer-second timestamps.
/// </summary>
public static class FestEngineSignature
{
    private const string SecretPrefix = "whsec_";
    private const string SignatureVersionPrefix = "v1,";
    private const long MaxTimestampSkewSeconds = 300;

    public static bool Verify(
        string? secret,
        string? webhookId,
        string? webhookTimestamp,
        string? webhookSignature,
        ReadOnlySpan<byte> body,
        DateTimeOffset now
    )
    {
        if (
            !TryDecodeSecret(secret, out var secretBytes)
            || string.IsNullOrEmpty(webhookId)
            || string.IsNullOrEmpty(webhookTimestamp)
            || string.IsNullOrEmpty(webhookSignature)
        )
        {
            return false;
        }

        if (!TryParseTimestamp(webhookTimestamp, out var timestamp))
        {
            return false;
        }

        var skew = now.ToUnixTimeSeconds() - timestamp;
        if (skew is < -MaxTimestampSkewSeconds or > MaxTimestampSkewSeconds)
        {
            return false;
        }

        var expected = ComputeSignature(secretBytes, webhookId, webhookTimestamp, body);
        return MatchesAnySignature(webhookSignature, expected);
    }

    public static string Sign(string secret, string webhookId, long timestamp, byte[] body)
    {
        if (!TryDecodeSecret(secret, out var secretBytes))
        {
            throw new ArgumentException("Invalid Standard Webhooks secret.", nameof(secret));
        }

        var ts = timestamp.ToString(CultureInfo.InvariantCulture);
        var digest = ComputeSignature(secretBytes, webhookId, ts, body);
        return SignatureVersionPrefix + Convert.ToBase64String(digest);
    }

    private static bool TryDecodeSecret(string? secret, out byte[] bytes)
    {
        bytes = [];
        if (string.IsNullOrEmpty(secret))
        {
            return false;
        }

        var encoded = secret.StartsWith(SecretPrefix, StringComparison.Ordinal)
            ? secret[SecretPrefix.Length..]
            : secret;
        if (string.IsNullOrEmpty(encoded))
        {
            return false;
        }

        try
        {
            var decoded = Convert.FromBase64String(encoded);
            if (decoded.Length == 0)
            {
                return false;
            }

            bytes = decoded;
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static bool TryParseTimestamp(string raw, out long timestamp)
    {
        // Reject fractional timestamps that some libraries accept.
        return long.TryParse(
            raw,
            NumberStyles.AllowLeadingSign,
            CultureInfo.InvariantCulture,
            out timestamp
        );
    }

    private static byte[] ComputeSignature(
        byte[] secretBytes,
        string webhookId,
        string webhookTimestamp,
        ReadOnlySpan<byte> body
    )
    {
        var prefix = Encoding.UTF8.GetBytes($"{webhookId}.{webhookTimestamp}.");
        var payload = new byte[prefix.Length + body.Length];
        prefix.CopyTo(payload, 0);
        body.CopyTo(payload.AsSpan(prefix.Length));
        return HMACSHA256.HashData(secretBytes, payload);
    }

    private static bool MatchesAnySignature(string header, byte[] expected)
    {
        foreach (
            var part in header.Split(
                ' ',
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
            )
        )
        {
            if (!part.StartsWith(SignatureVersionPrefix, StringComparison.Ordinal))
            {
                continue;
            }

            var encoded = part[SignatureVersionPrefix.Length..];
            byte[] candidate;
            try
            {
                candidate = Convert.FromBase64String(encoded);
            }
            catch (FormatException)
            {
                continue;
            }

            if (
                candidate.Length == expected.Length
                && CryptographicOperations.FixedTimeEquals(candidate, expected)
            )
            {
                return true;
            }
        }

        return false;
    }
}
