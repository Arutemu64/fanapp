using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using FanFan.Api.Common;
using FanFan.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace FanFan.Api.Features.Auth;

// ALTCHA v2. Keep the full solution server-side and expose only its prefix.
public sealed class Captcha(FanFanDbContext db, TimeProvider clock, IConfiguration config, IWebHostEnvironment host)
{
    private bool Enabled => config.GetValue("Altcha:Enabled", !host.IsDevelopment());

    public async Task<object?> IssueAsync()
    {
        if (!Enabled)
        {
            return null;
        }

        var password = RandomNumberGenerator.GetBytes(20);
        BinaryPrimitives.WriteInt32BigEndian(password.AsSpan(16), RandomNumberGenerator.GetInt32(500, 1001));
        var salt = RandomNumberGenerator.GetBytes(16);
        const int cost = 5000;
        var key = Rfc2898DeriveBytes.Pbkdf2(password, salt, cost, HashAlgorithmName.SHA256, 32);
        var challenge = new Challenge
        {
            Id = RandomNumberGenerator.GetHexString(64, true),
            Digest = Convert.ToHexStringLower(key),
            Expires = clock.GetUtcNow().AddMinutes(10)
        };
        db.Add(challenge);
        await db.SaveChangesAsync();
        return new
        {
            signature = challenge.Id,
            parameters = new Dictionary<string, object>
            {
                ["algorithm"] = "PBKDF2/SHA-256",
                ["cost"] = cost,
                ["keyLength"] = key.Length,
                ["nonce"] = Convert.ToHexStringLower(password.AsSpan(0, 16)),
                ["salt"] = Convert.ToHexStringLower(salt),
                ["keyPrefix"] = challenge.Digest[..32],
                ["expiresAt"] = challenge.Expires.ToUnixTimeSeconds()
            }
        };
    }

    public async Task VerifyAsync(string? token)
    {
        if (!Enabled)
        {
            return;
        }

        try
        {
            if (token is { Length: <= 8192 })
            {
                using var payload = JsonDocument.Parse(Convert.FromBase64String(token));
                var root = payload.RootElement;
                var id = root.GetProperty("challenge").GetProperty("signature").GetString();
                var key = root.GetProperty("solution").GetProperty("derivedKey").GetString();
                var now = clock.GetUtcNow();
                if (await db.Set<Challenge>().Where(c => c.Id == id && c.Digest == key && c.Expires > now)
                    .ExecuteDeleteAsync() == 1)
                {
                    return;
                }
            }
        }
        catch (Exception e) when (e is FormatException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw new AccessDeniedException("CAPTCHA_VERIFICATION_FAILED");
        }
        throw new AccessDeniedException("CAPTCHA_VERIFICATION_FAILED");
    }
}
