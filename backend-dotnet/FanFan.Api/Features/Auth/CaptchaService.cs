using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using FanFan.Api.Common;
using FanFan.Api.Configuration;
using Microsoft.Extensions.Options;

namespace FanFan.Api.Features.Auth;

/// <summary>
/// Stateless HMAC-signed ALTCHA v2 proof-of-work issuer and verifier (ADR-0037) with PostgreSQL
/// single-use replay protection recorded only after cryptographic verification passes.
/// </summary>
public sealed class CaptchaService(
    IOptions<FanFanOptions> options,
    TimeProvider clock,
    ExpiringStateStore stateStore
)
{
    private const string ChallengeAlgorithm = "PBKDF2/SHA-256";
    private const int ChallengeCost = 5_000;
    private const int CounterMin = 500;
    private const int CounterMax = 1_000;
    private const int KeyLengthBytes = 32;
    private const int ChallengeTtlSeconds = 600;
    private const int ChallengeIpMaxRequests = 60;
    private const int ChallengeIpWindowSeconds = 600;

    private readonly AltchaOptions _altcha = options.Value.Altcha;

    public async Task<CaptchaChallengeDto> IssueChallengeAsync(
        string? clientIp,
        CancellationToken cancellationToken
    )
    {
        if (!string.IsNullOrEmpty(clientIp))
        {
            await stateStore.HitRateLimitAsync(
                $"captcha:ip:{clientIp}",
                ChallengeIpMaxRequests,
                ChallengeIpWindowSeconds,
                ErrorCodes.TooManyLoginCodeRequests,
                cancellationToken
            );
        }

        if (!_altcha.IsConfigured)
        {
            return new CaptchaChallengeDto(null);
        }

        var (challengeSecret, keySecret) = DeriveSubkeys(_altcha.HmacKey);
        var nonceBytes = RandomNumberGenerator.GetBytes(16);
        var saltBytes = RandomNumberGenerator.GetBytes(16);
        var counter = RandomNumberGenerator.GetInt32(CounterMin, CounterMax + 1);

        Span<byte> password = stackalloc byte[20];
        nonceBytes.CopyTo(password);
        BinaryPrimitives.WriteUInt32BigEndian(password[16..], (uint)counter);

        var derivedKey = Rfc2898DeriveBytes.Pbkdf2(
            password,
            saltBytes,
            ChallengeCost,
            HashAlgorithmName.SHA256,
            KeyLengthBytes
        );

        var nonce = Convert.ToHexStringLower(nonceBytes);
        var salt = Convert.ToHexStringLower(saltBytes);
        var keyPrefix = Convert.ToHexStringLower(derivedKey.AsSpan(0, KeyLengthBytes / 2));
        var keySignature = HmacSha256Hex(keySecret, derivedKey);
        var expiresAt = clock.GetUtcNow().AddSeconds(ChallengeTtlSeconds).ToUnixTimeSeconds();

        var canonical = BuildCanonicalParametersJson(
            ChallengeAlgorithm,
            ChallengeCost,
            expiresAt,
            KeyLengthBytes,
            keyPrefix,
            keySignature,
            nonce,
            salt
        );
        var signature = HmacSha256Hex(challengeSecret, Encoding.UTF8.GetBytes(canonical));

        var challengeObj = new JsonObject
        {
            ["parameters"] = new JsonObject
            {
                ["algorithm"] = ChallengeAlgorithm,
                ["cost"] = ChallengeCost,
                ["keyLength"] = KeyLengthBytes,
                ["keyPrefix"] = keyPrefix,
                ["nonce"] = nonce,
                ["salt"] = salt,
                ["keySignature"] = keySignature,
                ["expiresAt"] = expiresAt,
            },
            ["signature"] = signature,
        };

        return new CaptchaChallengeDto(challengeObj);
    }

    public async Task VerifyAsync(string? token, CancellationToken cancellationToken)
    {
        if (!_altcha.IsConfigured)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(token) || token.Length > 4096)
        {
            throw new AccessDeniedException(ErrorCodes.CaptchaVerificationFailed);
        }

        string signature;
        int secondsLeft;

        try
        {
            var rawBytes = Convert.FromBase64String(token);
            using var document = JsonDocument.Parse(rawBytes);
            var root = document.RootElement;
            var challenge = root.GetProperty("challenge");
            var parameters = challenge.GetProperty("parameters");
            var solution = root.GetProperty("solution");

            // Reject unexpected parameter keys so only the signed canonical tuple is accepted.
            foreach (var prop in parameters.EnumerateObject())
            {
                if (
                    prop.Name
                    is not (
                        "algorithm"
                        or "cost"
                        or "expiresAt"
                        or "keyLength"
                        or "keyPrefix"
                        or "keySignature"
                        or "nonce"
                        or "salt"
                    )
                )
                {
                    throw new AccessDeniedException(ErrorCodes.CaptchaVerificationFailed);
                }
            }

            signature = challenge.GetProperty("signature").GetString() ?? string.Empty;
            var algorithm = parameters.GetProperty("algorithm").GetString() ?? string.Empty;
            var cost = parameters.GetProperty("cost").GetInt32();
            var expiresAt = parameters.GetProperty("expiresAt").GetInt64();
            var keyLength = parameters.GetProperty("keyLength").GetInt32();
            var keyPrefix = parameters.GetProperty("keyPrefix").GetString() ?? string.Empty;
            var keySignature = parameters.GetProperty("keySignature").GetString() ?? string.Empty;
            var nonce = parameters.GetProperty("nonce").GetString() ?? string.Empty;
            var salt = parameters.GetProperty("salt").GetString() ?? string.Empty;
            var derivedKeyHex = solution.GetProperty("derivedKey").GetString() ?? string.Empty;

            var nowUnix = clock.GetUtcNow().ToUnixTimeSeconds();
            if (
                expiresAt < nowUnix
                || string.IsNullOrEmpty(signature)
                || string.IsNullOrEmpty(keySignature)
                || !derivedKeyHex.StartsWith(keyPrefix, StringComparison.OrdinalIgnoreCase)
            )
            {
                throw new AccessDeniedException(ErrorCodes.CaptchaVerificationFailed);
            }

            var (challengeSecret, keySecret) = DeriveSubkeys(_altcha.HmacKey);
            var canonical = BuildCanonicalParametersJson(
                algorithm,
                cost,
                expiresAt,
                keyLength,
                keyPrefix,
                keySignature,
                nonce,
                salt
            );
            var expectedSignature = HmacSha256Hex(
                challengeSecret,
                Encoding.UTF8.GetBytes(canonical)
            );
            if (!FixedTimeHexEquals(signature, expectedSignature))
            {
                throw new AccessDeniedException(ErrorCodes.CaptchaVerificationFailed);
            }

            var derivedKeyBytes = Convert.FromHexString(derivedKeyHex);
            var expectedKeySignature = HmacSha256Hex(keySecret, derivedKeyBytes);
            if (
                derivedKeyBytes.Length != keyLength
                || !FixedTimeHexEquals(keySignature, expectedKeySignature)
            )
            {
                throw new AccessDeniedException(ErrorCodes.CaptchaVerificationFailed);
            }

            secondsLeft = (int)Math.Max(1L, expiresAt - nowUnix);
        }
        catch (Exception ex)
            when (ex
                    is not AccessDeniedException
                        and (
                            FormatException
                            or JsonException
                            or KeyNotFoundException
                            or InvalidOperationException
                            or OverflowException
                        )
            )
        {
            throw new AccessDeniedException(ErrorCodes.CaptchaVerificationFailed);
        }

        var spent = await stateStore.TryClaimOnceAsync(
            $"captcha:altcha:spent:{signature}",
            secondsLeft,
            cancellationToken
        );
        if (!spent)
        {
            throw new AccessDeniedException(ErrorCodes.CaptchaVerificationFailed);
        }
    }

    private static (byte[] ChallengeSecret, byte[] KeySecret) DeriveSubkeys(string masterKey)
    {
        var masterBytes = Encoding.UTF8.GetBytes(masterKey);
        var challengeHex = Convert.ToHexStringLower(
            HMACSHA256.HashData(masterBytes, "challenge-signature"u8)
        );
        var keyHex = Convert.ToHexStringLower(
            HMACSHA256.HashData(masterBytes, "derived-key-signature"u8)
        );
        return (Encoding.UTF8.GetBytes(challengeHex), Encoding.UTF8.GetBytes(keyHex));
    }

    private static string HmacSha256Hex(byte[] key, ReadOnlySpan<byte> data) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(key, data));

    private static bool FixedTimeHexEquals(string left, string right) =>
        left.Length == right.Length
        && CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(left),
            Encoding.ASCII.GetBytes(right)
        );

    private static string BuildCanonicalParametersJson(
        string algorithm,
        int cost,
        long expiresAt,
        int keyLength,
        string keyPrefix,
        string keySignature,
        string nonce,
        string salt
    )
    {
        return string.Concat(
            "{\"algorithm\":",
            JsonSerializer.Serialize(algorithm),
            ",\"cost\":",
            cost.ToString(CultureInfo.InvariantCulture),
            ",\"expiresAt\":",
            expiresAt.ToString(CultureInfo.InvariantCulture),
            ",\"keyLength\":",
            keyLength.ToString(CultureInfo.InvariantCulture),
            ",\"keyPrefix\":",
            JsonSerializer.Serialize(keyPrefix),
            ",\"keySignature\":",
            JsonSerializer.Serialize(keySignature),
            ",\"nonce\":",
            JsonSerializer.Serialize(nonce),
            ",\"salt\":",
            JsonSerializer.Serialize(salt),
            "}"
        );
    }
}
