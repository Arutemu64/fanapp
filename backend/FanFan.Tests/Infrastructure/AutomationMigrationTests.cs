using FanFan.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FanFan.Tests;

public sealed class AutomationMigrationTests(PostgresFixture database)
{
    [Fact]
    public async Task UpgradePreservesRevocationAndDistinguishesDeletedEditorsFromFestEngine()
    {
        await using var app = await database.CreateAppAsync();
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        const string previous = "20261220113724_RecordSessionEmailProof";
        await db.Database.MigrateAsync(previous);
        var bot = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var mailing = Guid.NewGuid();
        await db.Database.ExecuteSqlAsync(
            $"""
            DELETE FROM "UserPermissions" WHERE "UserId" = {bot};
            INSERT INTO "Mailings" ("Id", "ByUserId", "Status") VALUES ({mailing}, {bot}, 'Pending');
            INSERT INTO "ScheduleChanges" ("Id", "Type", "UserId", "MailingId", "NextEventChanged", "CreatedAt")
            VALUES (gen_random_uuid(), 'Moved', {bot}, {mailing}, false, now()),
                (gen_random_uuid(), 'Moved', NULL, gen_random_uuid(), false, now());
            INSERT INTO "SyncRuns" ("Id", "Source", "Status", "ByUserId")
            VALUES (gen_random_uuid(), 'Tcloud', 'Pending', {Guid.Empty});
            """
        );

        await db.Database.MigrateAsync();
        Assert.False(await db.FestivalSettings.Select(s => s.FestEngineEnabled).SingleAsync());
        Assert.Null(await db.SyncRuns.Select(r => r.ByUserId).SingleAsync());
        Assert.Null(await db.SyncRuns.Select(r => r.Trigger).SingleAsync());
        Assert.Null(await db.Mailings.Select(m => m.ByUserId).SingleAsync());
        var changes = await db.ScheduleChanges.AsNoTracking().ToListAsync();
        Assert.All(changes, c => Assert.Null(c.UserId));
        Assert.Equal(
            ScheduleChangeOrigin.FestEngine,
            changes.Single(c => c.MailingId == mailing).Origin
        );
        Assert.Equal(ScheduleChangeOrigin.User, changes.Single(c => c.MailingId != mailing).Origin);

        await db.Database.MigrateAsync(previous);
        Assert.False(await db.UserPermissions.AnyAsync(p => p.UserId == bot));
        Assert.Equal(bot, await db.Mailings.Select(m => m.ByUserId).SingleAsync());
        Assert.Equal(
            bot,
            await db
                .ScheduleChanges.Where(c => c.MailingId == mailing)
                .Select(c => c.UserId)
                .SingleAsync()
        );
        Assert.Null(
            await db
                .ScheduleChanges.Where(c => c.MailingId != mailing)
                .Select(c => c.UserId)
                .SingleAsync()
        );
    }
}
