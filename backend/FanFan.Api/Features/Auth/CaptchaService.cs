using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Altcha;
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

    public async Task<CaptchaChallengeResponse> IssueChallengeAsync(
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
            return new CaptchaChallengeResponse(null);
        }

        var (challengeSecret, keySecret) = DeriveSubkeys(_altcha.HmacKey);
        var challenge = AltchaPow.CreateChallenge(
            new CreateChallengeOptions
            {
                Algorithm = ChallengeAlgorithm,
                Cost = ChallengeCost,
                Counter = RandomNumberGenerator.GetInt32(CounterMin, CounterMax + 1),
                KeyLength = KeyLengthBytes,
                ExpiresAt = clock.GetUtcNow().AddSeconds(ChallengeTtlSeconds),
                HmacSignatureSecret = challengeSecret,
                HmacKeySignatureSecret = keySecret,
            }
        );
        return new CaptchaChallengeResponse(
            JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(
                JsonSerializer.SerializeToUtf8Bytes(challenge, AltchaJson.SerializerOptions)
            )
        );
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
            (signature, secondsLeft) = VerifyPayload(token);
        }
        catch (Exception ex) when (ex is FormatException or JsonException or AltchaException)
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

    private (string Signature, int SecondsLeft) VerifyPayload(string token)
    {
        var payload = JsonSerializer.Deserialize<Payload>(
            Convert.FromBase64String(token),
            AltchaJson.SerializerOptions
        );
        var now = clock.GetUtcNow().ToUnixTimeSeconds();
        if (
            payload?.Challenge?.Parameters?.ExpiresAt is not double expiresAt
            || expiresAt <= now
            || string.IsNullOrEmpty(payload.Challenge.Parameters.KeySignature)
            || string.IsNullOrEmpty(payload.Challenge.Signature)
            || string.IsNullOrEmpty(payload.Solution?.DerivedKey)
        )
        {
            throw new AccessDeniedException(ErrorCodes.CaptchaVerificationFailed);
        }

        var (challengeSecret, keySecret) = DeriveSubkeys(_altcha.HmacKey);
        var result = AltchaPow.VerifySolution(
            new VerifySolutionOptions
            {
                Challenge = payload.Challenge,
                Solution = payload.Solution,
                HmacSignatureSecret = challengeSecret,
                HmacKeySignatureSecret = keySecret,
            }
        );
        if (!result.Verified)
        {
            throw new AccessDeniedException(ErrorCodes.CaptchaVerificationFailed);
        }

        var signature = payload.Challenge.Signature;
        var secondsLeft = checked((int)(expiresAt - now));
        return (signature, secondsLeft);
    }

    // Keep both FanFan secrets stable for challenges issued before the rollout.
    private static (string ChallengeSecret, string KeySecret) DeriveSubkeys(string masterKey)
    {
        var masterBytes = Encoding.UTF8.GetBytes(masterKey);
        var challengeHex = Convert.ToHexStringLower(
            HMACSHA256.HashData(masterBytes, "challenge-signature"u8)
        );
        var keyHex = Convert.ToHexStringLower(
            HMACSHA256.HashData(masterBytes, "derived-key-signature"u8)
        );
        return (challengeHex, keyHex);
    }
}
