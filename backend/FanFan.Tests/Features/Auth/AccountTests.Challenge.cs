using System.Buffers.Binary;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FanFan.Api.Common;
using FanFan.Api.Data;
using FanFan.Api.Features.Auth;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FanFan.Tests;

public sealed partial class AccountTests
{
    [Fact]
    public async Task AltchaHmacChallengeVerifiesOnceAndRejectsReplayOrTampering()
    {
        var testHmacKey = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");
        await using var host = await CreateTestAppAsync(altchaHmacKey: testHmacKey);
        using var client = host.App.CreateClient();

        await using var scope = host.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        var cooldownsBefore = await db.Cooldowns.CountAsync();

        // Challenge issuance is stateless and must leave cooldowns untouched.
        var dto = await client.GetFromJsonAsync<JsonElement>("/auth/captcha-challenge");
        Assert.Equal(cooldownsBefore, await db.Cooldowns.CountAsync());

        var challenge = dto.GetProperty("challenge");
        var parameters = challenge.GetProperty("parameters");
        // The previous issuer signed these eight fields in ordinal order.
        var fields = parameters
            .EnumerateObject()
            .OrderBy(field => field.Name, StringComparer.Ordinal)
            .ToDictionary(field => field.Name, field => field.Value, StringComparer.Ordinal);
        Assert.Equal(8, fields.Count);
        var secret = Convert.ToHexStringLower(
            HMACSHA256.HashData(Encoding.UTF8.GetBytes(testHmacKey), "challenge-signature"u8)
        );
        var signature = HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(secret),
            JsonSerializer.SerializeToUtf8Bytes(fields)
        );
        Assert.Equal(
            Convert.ToHexStringLower(signature),
            challenge.GetProperty("signature").GetString()
        );
        var solvedToken = SolveAltchaChallenge(challenge, parameters);
        var captcha = scope.ServiceProvider.GetRequiredService<CaptchaService>();
        var tampered = Encoding
            .UTF8.GetString(Convert.FromBase64String(solvedToken))
            .Replace("\"cost\":5000", "\"cost\":1", StringComparison.Ordinal);
        var invalidToken = Convert.ToBase64String(Encoding.UTF8.GetBytes(tampered));
        Assert.NotEqual(solvedToken, invalidToken, StringComparer.Ordinal);
        await Assert.ThrowsAsync<AccessDeniedException>(() =>
            captcha.VerifyAsync(invalidToken, CancellationToken.None)
        );

        using var missingRes = await client.PostAsJsonAsync(
            "/auth/request-login-code",
            new { email = "altcha@example.org", captchaToken = (string?)null }
        );
        Assert.Equal(HttpStatusCode.Forbidden, missingRes.StatusCode);
        var missingProblem = await missingRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(
            ErrorCodes.CaptchaVerificationFailed,
            missingProblem.GetProperty("code").GetString()
        );

        using var validRes = await client.PostAsJsonAsync(
            "/auth/request-login-code",
            new { email = "altcha@example.org", captchaToken = solvedToken }
        );
        Assert.Equal(HttpStatusCode.NoContent, validRes.StatusCode);

        using var replayRes = await client.PostAsJsonAsync(
            "/auth/request-login-code",
            new { email = "altcha-second@example.org", captchaToken = solvedToken }
        );
        Assert.Equal(HttpStatusCode.Forbidden, replayRes.StatusCode);
        var replayProblem = await replayRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(
            ErrorCodes.CaptchaVerificationFailed,
            replayProblem.GetProperty("code").GetString()
        );
    }

    private static string SolveAltchaChallenge(JsonElement challenge, JsonElement parameters)
    {
        var nonceBytes = Convert.FromHexString(parameters.GetProperty("nonce").GetString()!);
        var saltBytes = Convert.FromHexString(parameters.GetProperty("salt").GetString()!);
        var cost = parameters.GetProperty("cost").GetInt32();
        var keyLength = parameters.GetProperty("keyLength").GetInt32();
        var keyPrefix = parameters.GetProperty("keyPrefix").GetString()!;

        Span<byte> password = stackalloc byte[20];
        nonceBytes.CopyTo(password);

        for (uint counter = 0; counter <= 5000; counter++)
        {
            BinaryPrimitives.WriteUInt32BigEndian(password[16..], counter);
            var derived = Rfc2898DeriveBytes.Pbkdf2(
                password,
                saltBytes,
                cost,
                HashAlgorithmName.SHA256,
                keyLength
            );
            var derivedHex = Convert.ToHexStringLower(derived);
            if (derivedHex.StartsWith(keyPrefix, StringComparison.OrdinalIgnoreCase))
            {
                var tokenJson = JsonSerializer.Serialize(
                    new
                    {
                        challenge,
                        solution = new
                        {
                            counter,
                            derivedKey = derivedHex,
                            time = 1,
                        },
                    }
                );
                return Convert.ToBase64String(Encoding.UTF8.GetBytes(tokenJson));
            }
        }

        throw new InvalidOperationException(
            "Failed to solve test ALTCHA challenge within expected counter range."
        );
    }

    [Fact]
    public async Task RateLimitAttemptsSurviveRequestRollback()
    {
        await using var host = await CreateTestAppAsync();
        await using var scope = host.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        var store = scope.ServiceProvider.GetRequiredService<ExpiringStateStore>();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await store.HitRateLimitAsync(
            "attempt",
            1,
            60,
            ErrorCodes.TooManyOtpAttempts,
            CancellationToken.None
        );
        await transaction.RollbackAsync();
        await Assert.ThrowsAsync<RateLimitedException>(() =>
            store.HitRateLimitAsync(
                "attempt",
                1,
                60,
                ErrorCodes.TooManyOtpAttempts,
                CancellationToken.None
            )
        );
    }

    [Fact]
    public async Task OnlyOneCallerCanReplaceAnExpiredCooldownAndReleaseIt()
    {
        await using var host = await CreateTestAppAsync();
        await using var scope = host.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        var store = scope.ServiceProvider.GetRequiredService<ExpiringStateStore>();
        Task<ExpiringStateStore.CooldownLease> ClaimAsync() =>
            store.ClaimCooldownAsync(
                "claim",
                60,
                ErrorCodes.NotificationsCheckTooFast,
                CancellationToken.None
            );

        var expired = await ClaimAsync();
        await db
            .Cooldowns.Where(c => c.Key == "claim")
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.ExpiresAt, DateTimeOffset.UnixEpoch));
        var claims = new[] { ClaimAsync(), ClaimAsync() };
        await Assert.ThrowsAsync<RateLimitedException>(() => Task.WhenAll(claims));
        var winner = await Assert.Single(claims, task => task.IsCompletedSuccessfully);
        await expired.ReleaseAsync();
        await Assert.ThrowsAsync<RateLimitedException>(ClaimAsync);
        await winner.ReleaseAsync();
        await ClaimAsync();
    }
}
