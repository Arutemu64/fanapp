using FanFan.Api.Data;
using FanFan.Api.Features.Notifications;
using FanFan.Api.Features.Sync;
using Microsoft.EntityFrameworkCore;
using Wolverine;
using Wolverine.EntityFrameworkCore;
using Wolverine.ErrorHandling;
using Wolverine.Postgresql;
using Wolverine.Runtime;

namespace FanFan.Api.Features.Realtime;

public static partial class BackgroundJobs
{
    public const string Schema = "jobs";

    [LoggerMessage(1, LogLevel.Error, "Failed to mark abandoned mailing as failed")]
    private static partial void LogAbandonFailed(ILogger logger, Exception exception);

    public static void Configure(WolverineOptions options, IConfiguration? configuration = null)
    {
        options.ApplicationAssembly = typeof(Program).Assembly;
        options.PersistMessagesWithPostgresqlUsingDataSourceFromContainer(
            sp => sp.GetRequiredService<Npgsql.NpgsqlDataSource>(),
            Schema
        );
        options.UseEntityFrameworkCoreTransactions();
        options.Policies.UseDurableLocalQueues();
        options.Durability.MessageDeduplicationMode = MessageDeduplicationMode.CompareByString;
        options.LocalQueueFor<ConfigUpdated>().Sequential();
        options.LocalQueueFor<ScheduleUpdated>().Sequential();
        options.LocalQueueFor<RunSyncCommand>().Sequential();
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
            .And(MarkAbandonedMailingAsync, "Mark abandoned mailing failed");
        options.Schedules.ScheduleRecurring<RemoveExpiredCodes>("30 4 * * *");
        options.Schedules.ScheduleRecurring<RecoverDueDeliveries>("* * * * *");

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

    internal static ValueTask MarkAbandonedMailingAsync(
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
            message is not ProcessBroadcastCommand
            && message is not ScheduleUpdated { ChangeId: not null }
        )
        {
            return;
        }

        try
        {
            await using var scope = services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
            var notifications = scope.ServiceProvider.GetRequiredService<NotificationService>();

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
                await notifications.MarkMailingFailedAsync(id, CancellationToken.None);
            }
        }
        catch (Exception cleanupError)
        {
            LogAbandonFailed(logger, cleanupError);
        }
    }
}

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

public sealed record ScheduleUpdated(
    Guid? ChangeId = null,
    Guid? RetractedMailingId = null,
    DateTimeOffset? OccurredAt = null
);

public static class ScheduleUpdatedHandler
{
    public static async Task Handle(
        ScheduleUpdated message,
        IServiceScopeFactory scopes,
        CancellationToken ct
    )
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        // Send only an invalidation. Even a delayed retry makes clients read the latest version.
        const string signal = """{"event":"schedule_updated"}""";
        await db.Database.ExecuteSqlAsync($"SELECT pg_notify('fanfan_live', {signal})", ct);

        if (message.RetractedMailingId is { } retractedMailingId)
        {
            var notifications = scope.ServiceProvider.GetRequiredService<NotificationService>();
            await notifications.DeleteMailingNotificationsAsync(retractedMailingId, ct);
        }

        if (message.ChangeId is { } changeId)
        {
            var scheduleNotifications =
                scope.ServiceProvider.GetRequiredService<ScheduleChangeNotifications>();
            await scheduleNotifications.SendAsync(changeId, message.OccurredAt, ct);
        }
    }
}
