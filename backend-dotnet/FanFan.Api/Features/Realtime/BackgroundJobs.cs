using FanFan.Api.Data;
using FanFan.Api.Features.Sync;
using Microsoft.EntityFrameworkCore;
using Wolverine;
using Wolverine.EntityFrameworkCore;
using Wolverine.ErrorHandling;
using Wolverine.Postgresql;

namespace FanFan.Api.Features.Realtime;

public static class BackgroundJobs
{
    public const string Schema = "jobs";

    public static void Configure(WolverineOptions options, IConfiguration? configuration = null)
    {
        options.ApplicationAssembly = typeof(Program).Assembly;
        options.PersistMessagesWithPostgresqlUsingDataSourceFromContainer(
            sp => sp.GetRequiredService<Npgsql.NpgsqlDataSource>(), Schema);
        options.UseEntityFrameworkCoreTransactions();
        options.Policies.UseDurableLocalQueues();
        options.Durability.MessageDeduplicationMode = MessageDeduplicationMode.CompareByString;
        options.LocalQueueFor<ConfigUpdated>().Sequential();
        options.LocalQueueFor<ScheduleUpdated>().Sequential();
        options.LocalQueueFor<RunSyncCommand>().Sequential();
        options.OnException<Exception>()
            .ScheduleRetry(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4))
            .Then.MoveToErrorQueue();
        options.Schedules.ScheduleRecurring<RemoveExpiredCodes>("30 4 * * *");

        var tcloudCron = configuration?["Scheduler:SyncTcloudCron"];
        if (!string.IsNullOrWhiteSpace(tcloudCron))
        {
            options.Schedules.ScheduleRecurring<ScheduledTcloudSync>(tcloudCron.Trim());
        }

        var cosplay2Cron = configuration?["Scheduler:SyncCosplay2Cron"];
        if (!string.IsNullOrWhiteSpace(cosplay2Cron))
        {
            options.Schedules.ScheduleRecurring<ScheduledCosplay2Sync>(cosplay2Cron.Trim());
        }
    }
}

public sealed record RemoveExpiredCodes;

public static class RemoveExpiredCodesHandler
{
    public static async Task Handle(RemoveExpiredCodes message, FanFanDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        await db.AuthCodes.Where(code => code.ExpiresAt <= now).ExecuteDeleteAsync(ct);
    }
}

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

public sealed record ScheduleUpdated(Guid? ChangeId = null, Guid? RetractedMailingId = null);

public static class ScheduleUpdatedHandler
{
    public static async Task Handle(ScheduleUpdated message, FanFanDbContext db, CancellationToken ct)
    {
        const string signal = """{"event":"schedule_updated"}""";
        await db.Database.ExecuteSqlAsync($"SELECT pg_notify('fanfan_live', {signal})", ct);
    }
}
