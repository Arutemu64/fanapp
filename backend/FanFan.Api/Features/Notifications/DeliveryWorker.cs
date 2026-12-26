using System.Data;
using FanFan.Api.Data;
using FanFan.Api.Integrations.Messaging;
using Microsoft.EntityFrameworkCore;
using Wolverine;

namespace FanFan.Api.Features.Notifications;

public sealed record DeliveryClaim(
    Guid Id,
    Guid NotificationId,
    Guid DestinationId,
    Guid Lease,
    int Attempts
);

public sealed partial class DeliveryWorker(
    IServiceScopeFactory scopes,
    TimeProvider clock,
    ILogger<DeliveryWorker> logger
)
{
    public const int MaxAttempts = 5;
    private const int ClaimBatchSize = 4;
    private static readonly TimeSpan DeliveryLease = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan SettlementMargin = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan SendTimeout = DeliveryLease - SettlementMargin;

    [LoggerMessage(
        1,
        LogLevel.Warning,
        "Unknown delivery outcome for delivery {DeliveryId} ({ErrorType})"
    )]
    private static partial void LogAmbiguousOutcome(
        ILogger logger,
        Guid deliveryId,
        string errorType
    );

    public async Task DeliverBatchAsync(DeliverBatchCommand command, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var (claims, hasMore) = await ClaimAsync(command, ct);
            if (claims.Count == 0 && !hasMore)
            {
                return;
            }

            await Task.WhenAll(claims.Select(claim => DeliverOneAsync(command.Channel, claim, ct)));
        }
    }

    public async Task<IReadOnlyList<DeliverBatchCommand>> FindDueBatchesAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        var now = clock.GetUtcNow();
        var rows = await db
            .NotificationDeliveries.AsNoTracking()
            .Where(d => d.DueAt != null && d.DueAt <= now)
            .GroupBy(d => new { d.BatchId, d.Channel })
            .Select(g => new
            {
                g.Key.BatchId,
                g.Key.Channel,
                Oldest = g.Min(x => x.DueAt),
            })
            .OrderBy(x => x.Oldest)
            .Take(100)
            .ToListAsync(ct);

        return rows.Select(r => new DeliverBatchCommand(r.BatchId, r.Channel)).ToList();
    }

    private async Task<(List<DeliveryClaim> Claims, bool HasMore)> ClaimAsync(
        DeliverBatchCommand command,
        CancellationToken ct
    )
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        var now = clock.GetUtcNow();
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var channelName = command.Channel.ToString();
        var rows = await db
            .NotificationDeliveries.FromSql(
                $"""
                SELECT * FROM "NotificationDeliveries"
                WHERE "BatchId" = {command.BatchId}
                    AND "Channel" = {channelName}
                    AND "DueAt" IS NOT NULL
                    AND "DueAt" <= {now}
                ORDER BY "DueAt", "Id"
                LIMIT {ClaimBatchSize}
                FOR UPDATE SKIP LOCKED
                """
            )
            .ToListAsync(ct);

        var claims = new List<DeliveryClaim>(rows.Count);
        foreach (var row in rows)
        {
            row.UpdatedAt = now;
            // A lost lease can mean the provider accepted the previous request.
            var uncertain = row.Status is DeliveryStatus.Sending or DeliveryStatus.Ambiguous;
            if (row.Attempts >= MaxAttempts || (uncertain && row.Channel != DeliveryChannel.Vk))
            {
                row.Status = DeliveryStatus.Ambiguous;
                row.DueAt = null;
                row.Lease = null;
                row.LastError ??= "LeaseExpired";
                continue;
            }

            row.Attempts += 1;
            row.Status = DeliveryStatus.Sending;
            var lease = Guid.CreateVersion7();
            row.Lease = lease;
            row.DueAt = now + DeliveryLease;
            claims.Add(
                new DeliveryClaim(
                    row.Id,
                    row.NotificationId,
                    row.DestinationId,
                    lease,
                    row.Attempts
                )
            );
        }

        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (claims, rows.Count == ClaimBatchSize);
    }

    private async Task DeliverOneAsync(
        DeliveryChannel channel,
        DeliveryClaim claim,
        CancellationToken ct
    )
    {
        var status = DeliveryStatus.Accepted;
        int? retryIn = null;
        string? error = null;

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(SendTimeout);
            await using var scope = scopes.CreateAsyncScope();
            switch (channel)
            {
                case DeliveryChannel.Telegram:
                    await scope
                        .ServiceProvider.GetRequiredService<TelegramSender>()
                        .SendTelegramAsync(claim.NotificationId, timeout.Token);
                    break;
                case DeliveryChannel.Vk:
                    await scope
                        .ServiceProvider.GetRequiredService<VkSender>()
                        .SendVkAsync(claim.NotificationId, timeout.Token);
                    break;
                case DeliveryChannel.Push:
                    await scope
                        .ServiceProvider.GetRequiredService<PushSender>()
                        .SendPushAsync(claim.NotificationId, claim.DestinationId, timeout.Token);
                    break;
            }
        }
        catch (UserNotReachableException ex)
        {
            status = DeliveryStatus.Skipped;
            error = ex.Message;
        }
        catch (UserRevokedChannelException)
        {
            status = DeliveryStatus.Skipped;
            error = nameof(UserRevokedChannelException);
        }
        catch (NotificationChannelUnavailableException)
        {
            status = DeliveryStatus.Failed;
            error = nameof(NotificationChannelUnavailableException);
        }
        catch (NotificationRetryAfterException ex)
        {
            status = DeliveryStatus.Failed;
            error = nameof(NotificationRetryAfterException);
            if (claim.Attempts < MaxAttempts)
            {
                status = DeliveryStatus.Retry;
                retryIn = Math.Max(1 << claim.Attempts, ex.RetryAfterSeconds);
            }
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            status = DeliveryStatus.Ambiguous;
            error = ex.GetType().Name;
            LogAmbiguousOutcome(logger, claim.Id, error);
            // VK reuses the same random_id across attempts.
            if (channel == DeliveryChannel.Vk && claim.Attempts < MaxAttempts)
            {
                retryIn = 10 * (1 << claim.Attempts);
            }
        }

        await SettleAsync(claim, status, error, retryIn, ct);
    }

    private async Task SettleAsync(
        DeliveryClaim claim,
        DeliveryStatus status,
        string? error,
        int? retryInSeconds,
        CancellationToken ct
    )
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        var now = clock.GetUtcNow();
        DateTimeOffset? nextDue = retryInSeconds is { } seconds ? now.AddSeconds(seconds) : null;

        await db
            .NotificationDeliveries.Where(d => d.Id == claim.Id && d.Lease == claim.Lease)
            .ExecuteUpdateAsync(
                s =>
                    s.SetProperty(d => d.Status, status)
                        .SetProperty(d => d.Lease, (Guid?)null)
                        .SetProperty(d => d.LastError, error)
                        .SetProperty(d => d.DueAt, nextDue)
                        .SetProperty(d => d.UpdatedAt, now),
                ct
            );
    }
}

public static class NotificationJobHandler
{
    public static async Task Handle(
        CreateNotificationCommand command,
        IServiceScopeFactory scopes,
        CancellationToken ct
    )
    {
        await using var scope = scopes.CreateAsyncScope();
        var fanOut = scope.ServiceProvider.GetRequiredService<NotificationFanOut>();
        await fanOut.ExecuteAsync([command.Notification], mailingId: null, ct: ct);
    }

    public static async Task Handle(
        ProcessBroadcastCommand command,
        IServiceScopeFactory scopes,
        CancellationToken ct
    )
    {
        await using var scope = scopes.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<BroadcastService>();
        await service.ProcessBroadcastAsync(command, ct);
    }

    public static async Task Handle(
        CancelMailingCommand command,
        IServiceScopeFactory scopes,
        CancellationToken ct
    )
    {
        await using var scope = scopes.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<BroadcastService>();
        await service.DeleteMailingNotificationsAsync(command.MailingId, ct);
    }

    public static Task Handle(
        DeliverBatchCommand command,
        DeliveryWorker worker,
        CancellationToken ct
    ) => worker.DeliverBatchAsync(command, ct);

    public static async Task Handle(
        RecoverDueDeliveries message,
        DeliveryWorker worker,
        IMessageBus bus,
        CancellationToken ct
    )
    {
        var dueBatches = await worker.FindDueBatchesAsync(ct);
        foreach (var batch in dueBatches)
        {
            await bus.PublishAsync(batch);
        }
    }
}
