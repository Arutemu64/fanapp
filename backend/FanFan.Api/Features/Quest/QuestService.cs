using System.Globalization;
using FanFan.Api.Common;
using FanFan.Api.Common.Identity;
using FanFan.Api.Data;
using FanFan.Api.Features.Notifications;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Wolverine.EntityFrameworkCore;

namespace FanFan.Api.Features.Quest;

public sealed partial class QuestService(
    FanFanDbContext db,
    IDbContextOutbox<FanFanDbContext> outbox,
    CurrentUserProvider currentUser,
    TimeProvider clock,
    ILogger<QuestService> logger
)
{
    [LoggerMessage(1, LogLevel.Information, "Quest award {AwardId} replayed for actor {ActorId}")]
    private static partial void LogAwardReplayed(ILogger logger, Guid awardId, Guid actorId);

    [LoggerMessage(
        2,
        LogLevel.Information,
        "Quest award {AwardId} of {Amount} points granted to {TargetUserId} by {ActorId}"
    )]
    private static partial void LogAwardCreated(
        ILogger logger,
        Guid awardId,
        Guid actorId,
        Guid targetUserId,
        int amount
    );

    [LoggerMessage(3, LogLevel.Information, "Quest award {AwardId} cancelled by {ActorId}")]
    private static partial void LogAwardCancelled(ILogger logger, Guid awardId, Guid actorId);

    public async Task<AwardQuestPointsResponse> AwardPointsAsync(
        AwardQuestPointsRequest input,
        CancellationToken ct
    )
    {
        var actorId = currentUser.RequireId();
        var settings = await GetEnabledSettingsAsync(ct);

        var message = input.Message.Trim();
        var player = await db
            .Users.AsNoTracking()
            .Where(u => u.Number == input.UserNumber)
            .Select(u => new { u.Id })
            .SingleOrDefaultAsync(ct)
            ?? throw new NotFoundException(ErrorCodes.UserNotFound);

        var existing = await db
            .QuestAwards.AsNoTracking()
            .SingleOrDefaultAsync(a => a.Id == input.AwardId, ct);
        if (existing is not null)
        {
            return VerifyReplay(existing, player.Id, input.Amount, message, actorId);
        }

        if (player.Id == actorId)
        {
            throw new ConstraintViolationException(ErrorCodes.CannotAwardSelf);
        }

        if (input.Amount < 1 || input.Amount > settings.QuestMaxAward)
        {
            throw new ConstraintViolationException(ErrorCodes.QuestAwardAmountOutOfRange);
        }

        var award = new QuestAwardEntity
        {
            Id = input.AwardId,
            UserId = player.Id,
            Amount = input.Amount,
            Message = message,
            AwardedBy = actorId,
            CreatedAt = clock.GetUtcNow(),
        };
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.QuestAwards.Add(award);
        await outbox.PublishAsync(
            new CreateNotificationCommand(
                new NewNotificationItem(
                    Id: Guid.CreateVersion7(),
                    UserId: player.Id,
                    Title: $"+{NotificationFormatting.FormatPoints(award.Amount)} в квесте",
                    Body: award.Message,
                    Type: NotificationType.Quest,
                    Path: "/profile/quest",
                    MailingId: null
                )
            )
        );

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
                .QuestAwards.AsNoTracking()
                .SingleOrDefaultAsync(a => a.Id == input.AwardId, ct);
            if (raced is not null)
            {
                return VerifyReplay(raced, player.Id, input.Amount, message, actorId);
            }

            throw new ConflictException(ErrorCodes.QuestAwardAlreadyExists);
        }

        await outbox.FlushOutgoingMessagesAsync();
        LogAwardCreated(logger, award.Id, actorId, player.Id, award.Amount);
        return new AwardQuestPointsResponse(award.Id);
    }

    public async Task<ListQuestAwardsResponse> ListAwardsAsync(
        int limit,
        string? cursor,
        bool canManage,
        CancellationToken ct
    )
    {
        var actorId = currentUser.RequireId();
        KeysetCursor.ValidatePageQuery(limit, cursor);
        var settings = await GetEnabledSettingsAsync(ct);

        var query = db.QuestAwards.AsNoTracking();
        if (!canManage)
        {
            query = query.Where(a => a.AwardedBy == actorId);
        }

        if (cursor is not null)
        {
            var after = KeysetCursor.Decode(cursor);
            query = query.Where(a =>
                EF.Functions.LessThan(
                    ValueTuple.Create(a.CreatedAt, a.Id),
                    ValueTuple.Create(after.T, after.Id)
                )
            );
        }

        var rows = await query
            .OrderByDescending(a => a.CreatedAt)
            .ThenByDescending(a => a.Id)
            .Take(limit + 1)
            .Select(a => new
            {
                a.Id,
                a.Amount,
                a.Message,
                a.CreatedAt,
                a.CancelledAt,
                User = new UserRefResponse(a.User!.Id, a.User.Username),
                AwardedBy = a.Awarder == null
                    ? null
                    : new UserRefResponse(a.Awarder.Id, a.Awarder.Username),
            })
            .ToListAsync(ct);

        string? nextCursor = null;
        if (rows.Count > limit)
        {
            rows.RemoveAt(limit);
            var last = rows[^1];
            nextCursor = KeysetCursor.Encode(last.CreatedAt, last.Id);
        }

        var cancelWindow = TimeSpan.FromMinutes(settings.QuestCancelWindowMinutes);
        var now = clock.GetUtcNow();
        var items = rows.Select(r =>
            {
                var refusal = GetCancelRefusal(
                    r.AwardedBy?.Id,
                    r.CreatedAt,
                    r.CancelledAt,
                    actorId,
                    canManage,
                    cancelWindow,
                    now
                );
                return new QuestAwardItemResponse(
                    r.Id,
                    r.Amount,
                    r.Message,
                    r.CreatedAt,
                    r.CancelledAt,
                    r.User,
                    r.AwardedBy,
                    refusal is null
                );
            })
            .ToList();

        return new ListQuestAwardsResponse(items, nextCursor);
    }

    public async Task CancelAwardAsync(Guid awardId, bool canManage, CancellationToken ct)
    {
        var actorId = currentUser.RequireId();
        var settings = await GetEnabledSettingsAsync(ct);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var award = await db
            .QuestAwards.FromSql(
                $"SELECT * FROM \"QuestAwards\" WHERE \"Id\" = {awardId} FOR UPDATE"
            )
            .SingleOrDefaultAsync(ct)
            ?? throw new NotFoundException(ErrorCodes.QuestAwardNotFound);

        var cancelWindow = TimeSpan.FromMinutes(settings.QuestCancelWindowMinutes);
        var now = clock.GetUtcNow();
        var refusal = GetCancelRefusal(
            award.AwardedBy,
            award.CreatedAt,
            award.CancelledAt,
            actorId,
            canManage,
            cancelWindow,
            now
        );
        if (refusal is not null)
        {
            throw refusal;
        }

        award.CancelledAt = now;
        award.CancelledBy = actorId;
        await outbox.PublishAsync(
            new CreateNotificationCommand(
                new NewNotificationItem(
                    Id: Guid.CreateVersion7(),
                    UserId: award.UserId,
                    Title: "Начисление отменено",
                    Body: $"−{NotificationFormatting.FormatPoints(award.Amount)}: {award.Message}",
                    Type: NotificationType.Quest,
                    Path: "/profile/quest",
                    MailingId: null
                )
            )
        );
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await outbox.FlushOutgoingMessagesAsync();

        LogAwardCancelled(logger, award.Id, actorId);
    }

    private AwardQuestPointsResponse VerifyReplay(
        QuestAwardEntity existing,
        Guid playerId,
        int amount,
        string message,
        Guid actorId
    )
    {
        var matches =
            existing.UserId == playerId
            && existing.Amount == amount
            && string.Equals(existing.Message, message, StringComparison.Ordinal)
            && existing.AwardedBy == actorId;
        if (!matches)
        {
            throw new ConflictException(ErrorCodes.QuestAwardAlreadyExists);
        }

        LogAwardReplayed(logger, existing.Id, actorId);
        return new AwardQuestPointsResponse(existing.Id);
    }

    private static AppException? GetCancelRefusal(
        Guid? awardedBy,
        DateTimeOffset createdAt,
        DateTimeOffset? cancelledAt,
        Guid byUserId,
        bool canManage,
        TimeSpan cancelWindow,
        DateTimeOffset now
    )
    {
        if (cancelledAt is not null)
        {
            return new ConflictException(ErrorCodes.QuestAwardAlreadyCancelled);
        }

        if (canManage)
        {
            return null;
        }

        if (byUserId != awardedBy)
        {
            return new AccessDeniedException();
        }

        if (now >= createdAt + cancelWindow)
        {
            return new ConflictException(ErrorCodes.QuestAwardCancelWindowExpired);
        }

        return null;
    }

    private async Task<FestivalSettingsEntity> GetEnabledSettingsAsync(CancellationToken ct)
    {
        var settings = await db
            .FestivalSettings.AsNoTracking()
            .SingleOrDefaultAsync(s => s.Id == FestivalSettingsEntity.SingletonId, ct)
            ?? throw new NotFoundException(ErrorCodes.AppSettingsNotFound);
        if (!settings.QuestEnabled)
        {
            throw new AccessDeniedException(ErrorCodes.QuestDisabled);
        }

        return settings;
    }
}
