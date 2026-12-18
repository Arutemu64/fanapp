using System.Text.Json;
using FanFan.Api.Common;
using FanFan.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using Wolverine.EntityFrameworkCore;

namespace FanFan.Api.Features.Notifications;

public sealed record SubscriptionReminderUpdates(
    IReadOnlyList<Guid> RemindedIds,
    IReadOnlyList<Guid> RearmedIds,
    Guid ChangeId
);

/// <summary>
/// Persists a notification audience and stages delivery rows and outbox commands in one transaction.
/// </summary>
public sealed class NotificationFanOut(
    FanFanDbContext db,
    IDbContextOutbox<FanFanDbContext> outbox,
    TimeProvider clock
)
{
    private const int ChunkSize = 500;

    public async Task ExecuteAsync(
        IReadOnlyList<NewNotificationItem> notifications,
        Guid? mailingId = null,
        SubscriptionReminderUpdates? reminderUpdates = null,
        CancellationToken ct = default
    )
    {
        if (notifications.Any(n => n.MailingId != mailingId))
        {
            throw new ArgumentException(
                "A fan-out delivers the notifications of one mailing.",
                nameof(notifications)
            );
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        MailingEntity? mailing = null;
        if (mailingId is { } targetMailingId)
        {
            mailing = await db
                .Mailings.FromSql(
                    $"SELECT * FROM \"Mailings\" WHERE \"Id\" = {targetMailingId} FOR UPDATE"
                )
                .SingleOrDefaultAsync(ct)
                ?? throw new NotFoundException(ErrorCodes.MailingNotFound);

            if (mailing.Status == MailingStatus.Cancelled)
            {
                throw new ConflictException(ErrorCodes.MailingCancelled);
            }

            if (mailing.Status != MailingStatus.Pending)
            {
                await transaction.RollbackAsync(ct);
                return;
            }
        }

        foreach (var chunk in notifications.Chunk(ChunkSize))
        {
            await StageChunkAsync(chunk, ct);
        }

        if (reminderUpdates is not null)
        {
            if (reminderUpdates.RemindedIds.Count > 0)
            {
                await db
                    .ScheduleSubscriptions.Where(s => reminderUpdates.RemindedIds.Contains(s.Id))
                    .ExecuteUpdateAsync(
                        s => s.SetProperty(x => x.RemindedByChangeId, reminderUpdates.ChangeId),
                        ct
                    );
            }

            if (reminderUpdates.RearmedIds.Count > 0)
            {
                await db
                    .ScheduleSubscriptions.Where(s => reminderUpdates.RearmedIds.Contains(s.Id))
                    .ExecuteUpdateAsync(
                        s => s.SetProperty(x => x.RemindedByChangeId, (Guid?)null),
                        ct
                    );
            }
        }

        if (mailing is not null)
        {
            mailing.Status = MailingStatus.Finished;
            mailing.TotalCount = notifications.Count;
            mailing.UpdatedAt = clock.GetUtcNow();
            await db.SaveChangesAsync(ct);
        }

        await transaction.CommitAsync(ct);
        await outbox.FlushOutgoingMessagesAsync();
    }

    private async Task StageChunkAsync(NewNotificationItem[] chunk, CancellationToken ct)
    {
        var insertedIds = await InsertNotificationsAsync(chunk, ct);
        if (insertedIds.Count == 0)
        {
            return;
        }

        var newlyInserted = chunk.Where(item => insertedIds.Contains(item.Id)).ToList();
        var userIds = newlyInserted.Select(item => item.UserId).Distinct().ToList();
        var subscriptions = await db
            .PushSubscriptions.AsNoTracking()
            .Where(s => userIds.Contains(s.UserId))
            .Select(s => new { s.UserId, s.Id })
            .ToListAsync(ct);

        var devicesByUser = subscriptions
            .GroupBy(s => s.UserId)
            .ToDictionary(g => g.Key, g => g.Select(x => x.Id).ToList());

        var batchId = Guid.CreateVersion7();
        var now = clock.GetUtcNow();
        var stagedChannels = new List<DeliveryChannel>
        {
            DeliveryChannel.Telegram,
            DeliveryChannel.Vk,
        };
        var hasPush = false;

        foreach (var item in newlyInserted)
        {
            db.NotificationDeliveries.Add(
                NewDelivery(batchId, item.Id, DeliveryChannel.Telegram, item.UserId, now)
            );
            db.NotificationDeliveries.Add(
                NewDelivery(batchId, item.Id, DeliveryChannel.Vk, item.UserId, now)
            );
            if (devicesByUser.TryGetValue(item.UserId, out var deviceIds))
            {
                hasPush = true;
                foreach (var deviceId in deviceIds)
                {
                    db.NotificationDeliveries.Add(
                        NewDelivery(batchId, item.Id, DeliveryChannel.Push, deviceId, now)
                    );
                }
            }
        }

        if (hasPush)
        {
            stagedChannels.Add(DeliveryChannel.Push);
        }

        await db.SaveChangesAsync(ct);

        var signal = JsonSerializer.Serialize(new { batch_id = batchId });
        await db.Database.ExecuteSqlAsync($"SELECT pg_notify('fanfan_live', {signal})", ct);

        foreach (var channel in stagedChannels)
        {
            await outbox.PublishAsync(new DeliverBatchCommand(batchId, channel));
        }
    }

    private async Task<HashSet<Guid>> InsertNotificationsAsync(
        NewNotificationItem[] chunk,
        CancellationToken ct
    )
    {
        var now = clock.GetUtcNow();
        await db.Database.OpenConnectionAsync(ct);

        await using var cmd = db.Database.GetDbConnection().CreateCommand();
        cmd.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();

        var values = new List<string>(chunk.Length);
        for (var i = 0; i < chunk.Length; i++)
        {
            var item = chunk[i];
            var sanitizedBody = NotificationHtml.Sanitize(item.Body);
            values.Add($"(@id{i}, @u{i}, @t{i}, @b{i}, @ty{i}, @p{i}, @m{i}, @e{i}, @now, @now)");
            cmd.Parameters.Add(new NpgsqlParameter($"id{i}", item.Id));
            cmd.Parameters.Add(new NpgsqlParameter($"u{i}", item.UserId));
            cmd.Parameters.Add(new NpgsqlParameter($"t{i}", item.Title));
            cmd.Parameters.Add(new NpgsqlParameter($"b{i}", sanitizedBody));
            cmd.Parameters.Add(new NpgsqlParameter($"ty{i}", item.Type.ToString()));
            cmd.Parameters.Add(new NpgsqlParameter($"p{i}", (object?)item.Path ?? DBNull.Value));
            cmd.Parameters.Add(
                new NpgsqlParameter($"m{i}", (object?)item.MailingId ?? DBNull.Value)
            );
            cmd.Parameters.Add(new NpgsqlParameter($"e{i}", (object?)item.EventId ?? DBNull.Value));
        }

        cmd.Parameters.Add(new NpgsqlParameter("now", now));
        cmd.CommandText = $"""
            INSERT INTO "Notifications"
                ("Id", "UserId", "Title", "Body", "Type", "Path", "MailingId", "EventId", "CreatedAt", "UpdatedAt")
            VALUES {string.Join(", ", values)}
            ON CONFLICT ("Id") DO NOTHING
            RETURNING "Id"
            """;

        var inserted = new HashSet<Guid>();
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            inserted.Add(reader.GetGuid(0));
        }

        return inserted;
    }

    private static NotificationDeliveryEntity NewDelivery(
        Guid batchId,
        Guid notificationId,
        DeliveryChannel channel,
        Guid destinationId,
        DateTimeOffset now
    ) =>
        new()
        {
            BatchId = batchId,
            NotificationId = notificationId,
            Channel = channel,
            DestinationId = destinationId,
            Status = DeliveryStatus.Pending,
            Attempts = 0,
            DueAt = now,
            CreatedAt = now,
            UpdatedAt = now,
        };
}
