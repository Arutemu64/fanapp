using FanFan.Api.Common;
using FanFan.Api.Common.Identity;
using FanFan.Api.Data;
using Microsoft.EntityFrameworkCore;
using Wolverine.EntityFrameworkCore;

namespace FanFan.Api.Features.Notifications;

public sealed class NotificationService(
    FanFanDbContext db,
    IDbContextOutbox<FanFanDbContext> outbox,
    CurrentUserProvider currentUser,
    ExpiringStateStore expiringState,
    TimeProvider clock
)
{
    private const int TestNotificationCooldownSeconds = 60;

    public async Task<ListUserNotificationsResponse> ListAsync(
        int limit,
        string? cursor,
        CancellationToken ct
    )
    {
        var userId = currentUser.RequireId();
        KeysetCursor.ValidatePageQuery(limit, cursor);

        var query = db.VisibleNotifications().Where(n => n.UserId == userId);
        if (cursor is not null)
        {
            var after = KeysetCursor.Decode(cursor);
            query = query.Where(n =>
                EF.Functions.LessThan(
                    ValueTuple.Create(n.CreatedAt, n.Id),
                    ValueTuple.Create(after.T, after.Id)
                )
            );
        }

        var rows = await query
            .OrderByDescending(n => n.CreatedAt)
            .ThenByDescending(n => n.Id)
            .Take(limit + 1)
            .Select(n => new NotificationResponse(
                n.Id,
                n.Title,
                n.Body,
                n.Type,
                n.Path,
                n.MailingId,
                n.CreatedAt,
                n.SeenAt
            ))
            .ToListAsync(ct);

        string? nextCursor = null;
        if (rows.Count > limit)
        {
            rows.RemoveAt(limit);
            var last = rows[^1];
            nextCursor = KeysetCursor.Encode(last.CreatedAt, last.Id);
        }

        return new ListUserNotificationsResponse(rows, nextCursor);
    }

    public async Task<UnreadNotificationsCountResponse> UnreadCountAsync(CancellationToken ct)
    {
        var userId = currentUser.RequireId();
        var count = await db.VisibleNotifications()
            .CountAsync(n => n.UserId == userId && n.SeenAt == null, ct);
        return new UnreadNotificationsCountResponse(count);
    }

    public async Task MarkAllReadAsync(CancellationToken ct)
    {
        var userId = currentUser.RequireId();
        var now = clock.GetUtcNow();
        await db
            .Notifications.Where(n => n.UserId == userId && n.SeenAt == null)
            .ExecuteUpdateAsync(
                s => s.SetProperty(n => n.SeenAt, now).SetProperty(n => n.UpdatedAt, now),
                ct
            );
    }

    public async Task MarkReadAsync(MarkNotificationsReadRequest input, CancellationToken ct)
    {
        if (input.NotificationIds.Count == 0)
        {
            return;
        }

        var userId = currentUser.RequireId();
        var now = clock.GetUtcNow();
        await db
            .Notifications.Where(n =>
                n.UserId == userId && input.NotificationIds.Contains(n.Id) && n.SeenAt == null
            )
            .ExecuteUpdateAsync(
                s => s.SetProperty(n => n.SeenAt, now).SetProperty(n => n.UpdatedAt, now),
                ct
            );
    }

    public async Task SendTestAsync(CancellationToken ct)
    {
        var userId = currentUser.RequireId();
        var lease = await expiringState.ClaimCooldownAsync(
            $"test_notification:{userId}",
            TestNotificationCooldownSeconds,
            ErrorCodes.TestNotificationTooFast,
            ct
        );

        try
        {
            var notification = new NewNotificationItem(
                Id: Guid.CreateVersion7(),
                UserId: userId,
                Title: "Тестовое уведомление",
                Body: "Проверка каналов уведомлений.\nЕсли канал подключён, ты получишь это сообщение.",
                Type: NotificationType.Test,
                Path: "/",
                MailingId: null
            );

            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await outbox.PublishAsync(new CreateNotificationCommand(notification));
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            await outbox.FlushOutgoingMessagesAsync();
        }
        catch
        {
            await lease.ReleaseAsync(CancellationToken.None);
            throw;
        }
    }
}

internal static class NotificationQueries
{
    internal static IQueryable<NotificationEntity> VisibleNotifications(this FanFanDbContext db) =>
        db
            .Notifications.AsNoTracking()
            .Where(n =>
                !db.Mailings.Any(m => m.Id == n.MailingId && m.Status == MailingStatus.Cancelled)
            );
}
