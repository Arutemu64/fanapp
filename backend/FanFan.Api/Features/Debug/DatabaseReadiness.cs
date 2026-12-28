using FanFan.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace FanFan.Api.Features.Debug;

internal sealed class DatabaseReadiness(FanFanDbContext db) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default
    )
    {
        var ready = await db.FestivalSettings.AnyAsync(
            settings => settings.Id == FestivalSettingsEntity.SingletonId,
            cancellationToken
        );
        return ready ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy();
    }
}
