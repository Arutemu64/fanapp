using FanFan.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace FanFan.Api.Features.Realtime;

public sealed record RemoveExpiredCodes;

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
        await db.AuthCodes.Where(code => code.ExpiresAt <= now).ExecuteDeleteAsync(ct);
    }
}
