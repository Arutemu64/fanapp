using FanFan.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace FanFan.Api.Features.Realtime;

public sealed record ConfigUpdated;

public static class ConfigUpdatedHandler
{
    public static async Task Handle(ConfigUpdated message, FanFanDbContext db, CancellationToken ct)
    {
        // Send only an invalidation. Even a delayed retry makes clients read the latest version.
        const string signal = """{"event":"config_updated"}""";
        await db.Database.ExecuteSqlAsync($"SELECT pg_notify('fanfan_live', {signal})", ct);
    }
}
