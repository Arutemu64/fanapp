using FanFan.Api.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace FanFan.Api.Data;

public sealed class DatabaseInitializer(
    IServiceScopeFactory scopes,
    IOptions<DatabaseOptions> database
) : IHostedLifecycleService
{
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StartedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    // Run after options validation but before Data Protection reads its EF key ring in StartAsync.
    public async Task StartingAsync(CancellationToken cancellationToken)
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
