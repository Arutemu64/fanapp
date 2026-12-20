using System.Text.Json;
using FanFan.Api.Common;
using FanFan.Api.Common.Identity;
using FanFan.Api.Data;
using FanFan.Api.Integrations.Push;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Wolverine.EntityFrameworkCore;

namespace FanFan.Api.Features.Notifications;

public sealed partial class NotificationService(
    FanFanDbContext db,
    IDbContextOutbox<FanFanDbContext> outbox,
    NotificationFanOut fanOut,
    CurrentUserProvider currentUser,
    ExpiringStateStore expiringState,
    TimeProvider clock,
    ILogger<NotificationService> logger
)
{
    private const int TestNotificationCooldownSeconds = 60;

    [LoggerMessage(1, LogLevel.Information, "Broadcast {MailingId} replayed for actor {ActorId}")]
    private static partial void LogBroadcastReplayed(ILogger logger, Guid mailingId, Guid actorId);

    [LoggerMessage(2, LogLevel.Information, "Broadcast {MailingId} queued by actor {ActorId}")]
    private static partial void LogBroadcastQueued(ILogger logger, Guid mailingId, Guid actorId);

    [LoggerMessage(
        3,
        LogLevel.Information,
        "Broadcast {MailingId} was cancelled before fan-out finished"
    )]
    private static partial void LogBroadcastCancelled(ILogger logger, Guid mailingId);

    [LoggerMessage(
        4,
        LogLevel.Information,
        "Mailing {MailingId} cancellation requested by actor {ActorId}"
    )]
    private static partial void LogMailingCancelRequested(
        ILogger logger,
        Guid mailingId,
        Guid actorId
    );

    [LoggerMessage(
        5,
        LogLevel.Information,
        "Mailing {MailingId} cancelled and notifications deleted"
    )]
    private static partial void LogMailingDeleted(ILogger logger, Guid mailingId);

    public async Task<ListUserNotificationsResponse> ListAsync(
        int limit,
        string? cursor,
        CancellationToken ct
    )
    {
        var userId = currentUser.RequireId();
        KeysetCursor.ValidatePageQuery(limit, cursor);

        var query = db.Notifications.AsNoTracking().Where(n => n.UserId == userId);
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
        var count = await db
            .Notifications.AsNoTracking()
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

    public async Task<SendBroadcastResponse> SendBroadcastAsync(
        SendBroadcastRequest input,
        CancellationToken ct
    )
    {
        var actorId = currentUser.RequireId();
        var existing = await db
            .Mailings.AsNoTracking()
            .SingleOrDefaultAsync(m => m.Id == input.MailingId, ct);
        if (existing is not null)
        {
            return VerifyBroadcastReplay(existing, actorId, input.Body, input.Roles);
        }

        var roleWireValues = input.Roles.Select(UserRoles.ToWireValue).ToList();
        var now = clock.GetUtcNow();
        var mailing = new MailingEntity
        {
            Id = input.MailingId,
            Status = MailingStatus.Pending,
            ByUserId = actorId,
            Body = input.Body,
            RolesJson = JsonSerializer.Serialize(roleWireValues),
            TotalCount = 0,
            CreatedAt = now,
            UpdatedAt = now,
        };

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.Mailings.Add(mailing);
        await outbox.PublishAsync(new ProcessBroadcastCommand(mailing.Id, input.Body, input.Roles));

        try
        {
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException ex)
            when (ex.InnerException
                    is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }
            )
        {
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            var raced = await db
                .Mailings.AsNoTracking()
                .SingleOrDefaultAsync(m => m.Id == input.MailingId, ct);
            if (raced is not null)
            {
                return VerifyBroadcastReplay(raced, actorId, input.Body, input.Roles);
            }

            throw new ConflictException(ErrorCodes.MailingAlreadyExists);
        }

        await outbox.FlushOutgoingMessagesAsync();
        LogBroadcastQueued(logger, mailing.Id, actorId);
        return new SendBroadcastResponse(mailing.Id);
    }

    public async Task ProcessBroadcastAsync(ProcessBroadcastCommand command, CancellationToken ct)
    {
        var roleWireValues = command
            .Roles.Select(UserRoles.ToWireValue)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var recipientIds = await db
            .Users.AsNoTracking()
            .Where(u => roleWireValues.Contains(u.Role))
            .Select(u => u.Id)
            .ToListAsync(ct);

        var notifications = recipientIds
            .Select(userId => new NewNotificationItem(
                Id: NotificationFormatting.NotificationIdForMailing(command.MailingId, userId),
                UserId: userId,
                Title: "Рассылка от организаторов",
                Body: command.Body,
                Type: NotificationType.Broadcast,
                Path: "/notifications",
                MailingId: command.MailingId
            ))
            .ToList();

        try
        {
            await fanOut.ExecuteAsync(notifications, command.MailingId, ct: ct);
        }
        catch (ConflictException ex) when (ex.Code == ErrorCodes.MailingCancelled)
        {
            LogBroadcastCancelled(logger, command.MailingId);
        }
    }

    public async Task<ListBroadcastsResponse> ListBroadcastsAsync(
        int limit,
        string? cursor,
        CancellationToken ct
    )
    {
        KeysetCursor.ValidatePageQuery(limit, cursor);

        IQueryable<MailingEntity> query = db
            .Mailings.FromSqlRaw(
                """SELECT * FROM "Mailings" WHERE jsonb_typeof("RolesJson") = 'array'"""
            )
            .AsNoTracking()
            .Include(m => m.ByUser);

        if (cursor is not null)
        {
            var after = KeysetCursor.Decode(cursor);
            query = query.Where(m =>
                EF.Functions.LessThan(
                    ValueTuple.Create(m.CreatedAt, m.Id),
                    ValueTuple.Create(after.T, after.Id)
                )
            );
        }

        var rows = await query
            .OrderByDescending(m => m.CreatedAt)
            .ThenByDescending(m => m.Id)
            .Take(limit + 1)
            .ToListAsync(ct);

        string? nextCursor = null;
        if (rows.Count > limit)
        {
            rows.RemoveAt(limit);
            var last = rows[^1];
            nextCursor = KeysetCursor.Encode(last.CreatedAt, last.Id);
        }

        var items = rows.Select(m => new MailingResponse(
                m.Id,
                m.Status,
                m.ByUser is null ? null : new UserRefResponse(m.ByUser.Id, m.ByUser.Username),
                m.Body,
                ParseRoles(m.RolesJson),
                m.TotalCount,
                m.CreatedAt
            ))
            .ToList();

        return new ListBroadcastsResponse(items, nextCursor);
    }

    public async Task CancelMailingAsync(Guid mailingId, CancellationToken ct)
    {
        var actorId = currentUser.RequireId();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var mailing = await db
            .Mailings.FromSql($"SELECT * FROM \"Mailings\" WHERE \"Id\" = {mailingId} FOR UPDATE")
            .SingleOrDefaultAsync(ct)
            ?? throw new NotFoundException(ErrorCodes.MailingNotFound);

        if (mailing.Status == MailingStatus.Cancelled)
        {
            throw new ConflictException(ErrorCodes.MailingCancelled);
        }

        mailing.Status = MailingStatus.Cancelled;
        mailing.UpdatedAt = clock.GetUtcNow();
        await outbox.PublishAsync(new CancelMailingCommand(mailing.Id));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await outbox.FlushOutgoingMessagesAsync();

        LogMailingCancelRequested(logger, mailing.Id, actorId);
    }

    public async Task MarkMailingFailedAsync(Guid mailingId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        await db
            .Mailings.Where(m => m.Id == mailingId && m.Status == MailingStatus.Pending)
            .ExecuteUpdateAsync(
                s =>
                    s.SetProperty(m => m.Status, MailingStatus.Failed)
                        .SetProperty(m => m.UpdatedAt, now),
                ct
            );
    }

    public async Task DeleteMailingNotificationsAsync(Guid mailingId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db
            .Mailings.Where(m => m.Id == mailingId)
            .ExecuteUpdateAsync(
                s =>
                    s.SetProperty(m => m.Status, MailingStatus.Cancelled)
                        .SetProperty(m => m.UpdatedAt, now),
                ct
            );
        await db.Notifications.Where(n => n.MailingId == mailingId).ExecuteDeleteAsync(ct);
        await tx.CommitAsync(ct);

        LogMailingDeleted(logger, mailingId);
    }

    public async Task CreatePushSubscriptionAsync(
        CreatePushSubscriptionRequest input,
        CancellationToken ct
    )
    {
        if (!WebPushClient.IsSafeEndpointSyntax(input.Endpoint, out _))
        {
            throw new InputValidationException([
                new ValidationErrorDetail(
                    ["body", "endpoint"],
                    "invalid",
                    new Dictionary<string, object>(StringComparer.Ordinal)
                ),
            ]);
        }

        var userId = currentUser.RequireId();
        db.PushSubscriptions.Add(
            new PushSubscriptionEntity
            {
                UserId = userId,
                Endpoint = input.Endpoint,
                P256dh = input.P256dh,
                Auth = input.Auth,
            }
        );

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex)
            when (ex.InnerException
                    is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }
            )
        {
            throw new ConflictException(ErrorCodes.PushSubscriptionAlreadyExists);
        }
    }

    public async Task<CheckPushSubscriptionResponse> CheckPushSubscriptionAsync(
        CheckPushSubscriptionRequest input,
        CancellationToken ct
    )
    {
        var userId = currentUser.RequireId();
        var subscribed = await db
            .PushSubscriptions.AsNoTracking()
            .AnyAsync(s => s.UserId == userId && s.Endpoint == input.Endpoint, ct);
        return new CheckPushSubscriptionResponse(subscribed);
    }

    public async Task DeletePushSubscriptionAsync(
        DeletePushSubscriptionRequest input,
        CancellationToken ct
    )
    {
        var userId = currentUser.RequireId();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var subscription = await db
            .PushSubscriptions.FromSql(
                $"SELECT * FROM \"PushSubscriptions\" WHERE \"Endpoint\" = {input.Endpoint} FOR UPDATE"
            )
            .SingleOrDefaultAsync(ct)
            ?? throw new NotFoundException(ErrorCodes.PushSubscriptionNotFound);

        if (subscription.UserId != userId)
        {
            throw new AccessDeniedException();
        }

        db.PushSubscriptions.Remove(subscription);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private SendBroadcastResponse VerifyBroadcastReplay(
        MailingEntity existing,
        Guid actorId,
        string body,
        IReadOnlyList<UserRole> roles
    )
    {
        var existingRoles = ParseRoles(existing.RolesJson);
        var matches =
            existing.ByUserId == actorId
            && string.Equals(existing.Body, body, StringComparison.Ordinal)
            && existing.RolesJson is not null
            && existingRoles.ToHashSet().SetEquals(roles);

        if (!matches)
        {
            throw new ConflictException(ErrorCodes.MailingAlreadyExists);
        }

        LogBroadcastReplayed(logger, existing.Id, actorId);
        return new SendBroadcastResponse(existing.Id);
    }

    private static List<UserRole> ParseRoles(string? rolesJson)
    {
        if (string.IsNullOrWhiteSpace(rolesJson))
        {
            return [];
        }

        var rawRoles = JsonSerializer.Deserialize<List<string>>(rolesJson);
        if (rawRoles is null)
        {
            return [];
        }

        var result = new List<UserRole>(rawRoles.Count);
        foreach (var raw in rawRoles)
        {
            if (UserRoles.TryParse(raw, out var role))
            {
                result.Add(role);
            }
        }

        return result;
    }
}
