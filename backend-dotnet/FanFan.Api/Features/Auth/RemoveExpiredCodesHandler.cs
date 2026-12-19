using FanFan.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace FanFan.Api.Features.Realtime;

public sealed record RemoveExpiredCodes;

/// <summary>
/// Retention job: removes expired sessions, OTP codes, rate-limit buckets, and cooldowns.
/// </summary>
public static class RemoveExpiredCodesHandler
{
    public static async Task Handle(
        RemoveExpiredCodes message,
        FanFanDbContext db,
        TimeProvider clock,
        CancellationToken ct
    )
    {
        var now = clock.GetUtcNow();
        await db.AuthSessions.Where(s => s.ExpiresAt <= now).ExecuteDeleteAsync(ct);
        await db.AuthCodes.Where(code => code.ExpiresAt <= now).ExecuteDeleteAsync(ct);
        await db.RateLimits.Where(r => r.ExpiresAt <= now).ExecuteDeleteAsync(ct);
        await db.Cooldowns.Where(c => c.ExpiresAt <= now).ExecuteDeleteAsync(ct);
    }
}
