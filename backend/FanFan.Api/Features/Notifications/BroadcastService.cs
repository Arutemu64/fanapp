using System.Text.Json;
using FanFan.Api.Common;
using FanFan.Api.Common.Identity;
using FanFan.Api.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Wolverine.EntityFrameworkCore;

namespace FanFan.Api.Features.Notifications;

public sealed partial class BroadcastService(
    FanFanDbContext db,
    IDbContextOutbox<FanFanDbContext> outbox,
    NotificationFanOut fanOut,
    CurrentUserProvider currentUser,
    TimeProvider clock,
    ILogger<NotificationService> logger
)
{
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
        if (!await CancelAsync(db, mailingId, clock.GetUtcNow(), ct))
        {
            if (!await db.Mailings.AnyAsync(m => m.Id == mailingId, ct))
            {
                throw new NotFoundException(ErrorCodes.MailingNotFound);
            }
            throw new ConflictException(ErrorCodes.MailingCancelled);
        }

        await outbox.PublishAsync(new CancelMailingCommand(mailingId));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await outbox.FlushOutgoingMessagesAsync();

        LogMailingCancelRequested(logger, mailingId, actorId);
    }

    internal static async Task MarkMailingFailedAsync(
        FanFanDbContext db,
        Guid mailingId,
        DateTimeOffset now,
        CancellationToken ct
    )
    {
        await db
            .Mailings.Where(m => m.Id == mailingId && m.Status == MailingStatus.Pending)
            .ExecuteUpdateAsync(
                s =>
                    s.SetProperty(m => m.Status, MailingStatus.Failed)
                        .SetProperty(m => m.UpdatedAt, now),
                ct
            );
    }

    internal static async Task<bool> CancelAsync(
        FanFanDbContext db,
        Guid mailingId,
        DateTimeOffset now,
        CancellationToken ct
    )
    {
        var changed = await db
            .Mailings.Where(m => m.Id == mailingId && m.Status != MailingStatus.Cancelled)
            .ExecuteUpdateAsync(
                s =>
                    s.SetProperty(m => m.Status, MailingStatus.Cancelled)
                        .SetProperty(m => m.UpdatedAt, now),
                ct
            );
        if (changed == 0)
        {
            return false;
        }
        const string signal = """{"event":"notifications_updated"}""";
        await db.Database.ExecuteSqlAsync($"SELECT pg_notify('fanfan_live', {signal})", ct);
        return true;
    }

    public async Task DeleteMailingNotificationsAsync(Guid mailingId, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Persisted undo jobs from earlier releases may still need to cancel the mailing.
        await CancelAsync(db, mailingId, clock.GetUtcNow(), ct);
        await db.Notifications.Where(n => n.MailingId == mailingId).ExecuteDeleteAsync(ct);
        await tx.CommitAsync(ct);

        LogMailingDeleted(logger, mailingId);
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
