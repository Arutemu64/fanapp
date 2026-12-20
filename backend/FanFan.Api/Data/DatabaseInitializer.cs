using FanFan.Api.Common;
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

        await EnsureSystemAccountsAsync(db, cancellationToken);
    }

    private static async Task EnsureSystemAccountsAsync(
        FanFanDbContext db,
        CancellationToken cancellationToken
    )
    {
        if (!await db.Users.AnyAsync(x => x.Id == UserEntity.SystemUserId, cancellationToken))
        {
            db.Users.Add(
                new UserEntity
                {
                    Id = UserEntity.SystemUserId,
                    Username = "system",
                    AvatarSeed = "system",
                    Number = 0,
                    ReceiveAllAnnouncements = false,
                    ReceiveTelegramNotifications = true,
                    ReceiveVkNotifications = false,
                    Role = "organizer",
                }
            );
            await db.SaveChangesAsync(cancellationToken);
        }

        if (!await db.Users.AnyAsync(x => x.Id == UserEntity.StageConsoleUserId, cancellationToken))
        {
            db.Users.Add(
                new UserEntity
                {
                    Id = UserEntity.StageConsoleUserId,
                    Username = "festengine-bot",
                    AvatarSeed = "festengine",
                    Number = 1,
                    ReceiveAllAnnouncements = false,
                    ReceiveTelegramNotifications = false,
                    ReceiveVkNotifications = false,
                    Role = "organizer",
                }
            );
            db.UserPermissions.Add(
                new UserPermissionEntity
                {
                    Id = UserEntity.StageConsolePermissionId,
                    UserId = UserEntity.StageConsoleUserId,
                    Permission = Permissions.ScheduleManage,
                }
            );
            await db.SaveChangesAsync(cancellationToken);
        }
    }
}
