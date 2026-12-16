using FanFan.Api.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace FanFan.Api.Data;

public sealed class DatabaseInitializer(IServiceScopeFactory scopes, IOptions<DatabaseOptions> database) : IHostedService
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

        // Guard against an operator truncating app_settings after migrations ran.
        var exists = await db.AppSettings
            .AnyAsync(x => x.Id == AppSettingsEntity.SingletonId, cancellationToken);
        if (!exists)
        {
            db.AppSettings.Add(new AppSettingsEntity());
            await db.SaveChangesAsync(cancellationToken);
        }
    }
}
