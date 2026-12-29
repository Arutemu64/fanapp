using FanFan.Api.Data;
using FanFan.Api.Features.Notifications;
using FanFan.Api.Features.Realtime;
using FanFan.Api.Features.Sync;
using Microsoft.EntityFrameworkCore;
using Wolverine;
using Wolverine.EntityFrameworkCore;
using Wolverine.ErrorHandling;
using Wolverine.Postgresql;
using Wolverine.Runtime;

namespace FanFan.Api.Jobs;

public static partial class BackgroundJobs
{
    public const string Schema = "jobs";
    public static readonly TimeSpan DeadLetterRetention = TimeSpan.FromDays(7);

    [LoggerMessage(1, LogLevel.Error, "Failed to mark abandoned job as failed")]
    private static partial void LogAbandonFailed(ILogger logger, Exception exception);

    public static void Configure(WolverineOptions options, IConfiguration configuration)
    {
        options.ApplicationAssembly = typeof(Program).Assembly;
#if !DEBUG
        options.CodeGeneration.TypeLoadMode = JasperFx.CodeGeneration.TypeLoadMode.Static;
#endif
        options.PersistMessagesWithPostgresqlUsingDataSourceFromContainer(
            sp => sp.GetRequiredService<Npgsql.NpgsqlDataSource>(),
            Schema
        );
        options.UseEntityFrameworkCoreTransactions();
        options.Policies.UseDurableLocalQueues();
        options.Durability.MessageDeduplicationMode = MessageDeduplicationMode.CompareByString;
        options.Durability.DeadLetterQueueExpirationEnabled = true;
        options.Durability.DeadLetterQueueExpiration = DeadLetterRetention;
        options.LocalQueueFor<ConfigUpdated>().Sequential();
        options.LocalQueueFor<ScheduleUpdated>().Sequential();
        options.LocalQueueFor<RunSyncCommand>();
        options.LocalQueueFor<CreateNotificationCommand>();
        options.LocalQueueFor<ProcessBroadcastCommand>();
        options.LocalQueueFor<CancelMailingCommand>();
        options.LocalQueueFor<DeliverBatchCommand>();
        options
            .OnException<Exception>()
            .ScheduleRetry(
                TimeSpan.FromSeconds(1),
                TimeSpan.FromSeconds(2),
                TimeSpan.FromSeconds(4)
            )
            .Then.MoveToErrorQueue()
            .And(MarkAbandonedJobAsync, "Mark abandoned job failed");

        var timeZone = ResolveTimeZone(configuration["Timezone"]);
        ScheduleIfConfigured<RecoverDueDeliveries>(options, "* * * * *", timeZone);
        ScheduleIfConfigured<RecoverSyncRuns>(options, "*/5 * * * *", timeZone);
        ScheduleIfConfigured<PurgeNotifications>(
            options,
            configuration["Scheduler:NotificationRetentionCron"],
            timeZone
        );
        ScheduleIfConfigured<RemoveExpiredCodes>(
            options,
            configuration["Scheduler:ExpiredStateRetentionCron"],
            timeZone
        );
        ScheduleIfConfigured<ScheduledTcloudSync>(
            options,
            configuration["Scheduler:SyncTcloudCron"],
            timeZone
        );
        ScheduleIfConfigured<ScheduledCosplay2Sync>(
            options,
            configuration["Scheduler:SyncCosplay2Cron"],
            timeZone
        );
    }

    private static TimeZoneInfo ResolveTimeZone(string? raw)
    {
        return TimeZoneInfo.TryFindSystemTimeZoneById(raw ?? string.Empty, out var tz)
            ? tz
            : TimeZoneInfo.Utc;
    }

    private static void ScheduleIfConfigured<T>(
        WolverineOptions options,
        string? cron,
        TimeZoneInfo timeZone
    )
        where T : class, new()
    {
        if (string.IsNullOrWhiteSpace(cron))
        {
            return;
        }

        var trimmed = cron.Trim();
        if (CronSchedule.TryParse(trimmed, timeZone, out var schedule))
        {
            options.Schedules.ScheduleRecurring<T>(schedule);
        }
    }

    internal static ValueTask MarkAbandonedJobAsync(
        IWolverineRuntime runtime,
        IEnvelopeLifecycle lifecycle,
        Exception exception
    ) =>
        MarkAbandonedMessageAsync(
            lifecycle.Envelope?.Message,
            runtime.Services,
            runtime.LoggerFactory.CreateLogger("FanFan.BackgroundJobs")
        );

    internal static async ValueTask MarkAbandonedMessageAsync(
        object? message,
        IServiceProvider services,
        ILogger logger
    )
    {
        if (
            message is not RunSyncCommand
            && message is not ProcessBroadcastCommand
            && message is not ScheduleUpdated { ChangeId: not null }
        )
        {
            return;
        }

        try
        {
            await using var scope = services.CreateAsyncScope();
            if (message is RunSyncCommand sync)
            {
                await scope.ServiceProvider.GetRequiredService<SyncRunTracker>().AbandonAsync(sync);
                return;
            }
            var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();

            Guid? mailingId = message switch
            {
                ProcessBroadcastCommand broadcast => broadcast.MailingId,
                ScheduleUpdated { ChangeId: { } changeId } => await db
                    .ScheduleChanges.AsNoTracking()
                    .Where(c => c.Id == changeId)
                    .Select(c => (Guid?)c.MailingId)
                    .SingleOrDefaultAsync(CancellationToken.None),
                _ => null,
            };

            if (mailingId is { } id)
            {
                var now = scope.ServiceProvider.GetRequiredService<TimeProvider>().GetUtcNow();
                await BroadcastService.MarkMailingFailedAsync(db, id, now, CancellationToken.None);
            }
        }
        catch (Exception cleanupError)
        {
            LogAbandonFailed(logger, cleanupError);
        }
    }
}
