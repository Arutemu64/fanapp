using FanFan.Api.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace FanFan.Api.Data;

public sealed class DatabaseInitializer(
    IServiceScopeFactory scopes,
    IOptions<DatabaseOptions> database
) : IHostedService
{
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (!database.Value.MigrateOnStartup)
        {
            return;
        }

        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        await db.Database.MigrateAsync(cancellationToken);

        // Guard against an operator truncating seeded rows after migrations ran.
        if (
            !await db.FestivalSettings.AnyAsync(
                x => x.Id == FestivalSettingsEntity.SingletonId,
                cancellationToken
            )
        )
        {
            db.FestivalSettings.Add(SeedData.CreateFestivalSettings());
            await db.SaveChangesAsync(cancellationToken);
        }
    }
}
