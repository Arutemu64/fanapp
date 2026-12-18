using System.Globalization;
using FanFan.Api.Common;
using FanFan.Api.Data;
using FanFan.Api.Features.Auth;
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
    private const int LeaderboardSize = 10;
    private const int MaxPlayerSearchResults = 10;

    private sealed class PlayerRow
    {
        public Guid Id { get; init; }

        public int Number { get; init; }

        public string Username { get; init; } = string.Empty;

        public string AvatarSeed { get; init; } = string.Empty;

        public int Points { get; init; }
    }

    private sealed class LeaderboardRow
    {
        public int Rank { get; init; }

        public int Points { get; init; }

        public Guid Id { get; init; }

        public int Number { get; init; }

        public string Username { get; init; } = string.Empty;

        public string AvatarSeed { get; init; } = string.Empty;
    }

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

    public async Task<GetQuestOutput> GetQuestAsync(CancellationToken ct)
    {
        var userId = currentUser.RequireId();
        await GetEnabledSettingsAsync(ct);

        var rows = await db
            .Database.SqlQuery<LeaderboardRow>(
                $"""
                WITH totals AS (
                    SELECT
                        "UserId",
                        SUM("Amount")::int AS "Points",
                        MAX("CreatedAt") AS "ReachedAt"
                    FROM "QuestAwards"
                    WHERE "CancelledAt" IS NULL
                    GROUP BY "UserId"
                ),
                ranked AS (
                    SELECT
                        "UserId",
                        "Points",
                        ROW_NUMBER() OVER (
                            ORDER BY "Points" DESC, "ReachedAt" ASC, "UserId" ASC
                        )::int AS "Rank"
                    FROM totals
                    WHERE "Points" > 0
                )
                SELECT
                    r."Rank",
                    r."Points",
                    u."Id",
                    u."Number",
                    u."Username",
                    u."AvatarSeed"
                FROM ranked r
                INNER JOIN "Users" u ON u."Id" = r."UserId"
                WHERE r."Rank" <= {LeaderboardSize} OR r."UserId" = {userId}
                ORDER BY r."Rank"
                """
            )
            .ToListAsync(ct);

        var top = new List<LeaderboardEntryDto>();
        LeaderboardEntryDto? own = null;
        foreach (var row in rows)
        {
            var entry = new LeaderboardEntryDto(
                row.Rank,
                new QuestPlayerDto(row.Id, row.Number, row.Username, row.AvatarSeed, row.Points)
            );
            if (row.Rank <= LeaderboardSize)
            {
                top.Add(entry);
            }

            if (row.Id == userId)
            {
                own = entry;
            }
        }

        if (own is null)
        {
            return new GetQuestOutput(0, null, top, null);
        }

        var ownEntry = own.Rank > LeaderboardSize ? own : null;
        return new GetQuestOutput(own.Player.Points, own.Rank, top, ownEntry);
    }

    public async Task<ListQuestHistoryOutput> ListHistoryAsync(
        int limit,
        string? cursor,
        CancellationToken ct
    )
    {
        var userId = currentUser.RequireId();
        KeysetCursor.ValidatePageQuery(limit, cursor);
        await GetEnabledSettingsAsync(ct);

        var query = db.QuestAwards.AsNoTracking().Where(a => a.UserId == userId);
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
            .Select(a => new QuestHistoryItemDto(
                a.Id,
                a.Amount,
                a.Message,
                a.CreatedAt,
                a.CancelledAt
            ))
            .ToListAsync(ct);

        string? nextCursor = null;
        if (rows.Count > limit)
        {
            rows.RemoveAt(limit);
            var last = rows[^1];
            nextCursor = KeysetCursor.Encode(last.CreatedAt, last.Id);
        }

        return new ListQuestHistoryOutput(rows, nextCursor);
    }

    public async Task<FindQuestPlayersOutput> FindPlayersAsync(
        string rawQuery,
        CancellationToken ct
    )
    {
        if (string.IsNullOrEmpty(rawQuery) || rawQuery.Length > 64)
        {
            throw new InputValidationException([
                new ValidationErrorDetail(
                    ["query", "q"],
                    "value_error",
                    new Dictionary<string, object>(StringComparer.Ordinal)
                ),
            ]);
        }

        await GetEnabledSettingsAsync(ct);

        var term = rawQuery.Trim();
        var pattern = EscapePrefixLike(term.ToLowerInvariant());
        var numberFilter =
            int.TryParse(term, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)
            && term.All(char.IsAsciiDigit)
            && parsed is >= UserEntity.MinGeneratedNumber and <= UserEntity.MaxGeneratedNumber
                ? (int?)parsed
                : null;

        var rows = numberFilter is { } number
            ? await db
                .Database.SqlQuery<PlayerRow>(
                    $"""
                    WITH live_points AS (
                        SELECT "UserId", SUM("Amount")::int AS "Points"
                        FROM "QuestAwards"
                        WHERE "CancelledAt" IS NULL
                        GROUP BY "UserId"
                    )
                    SELECT
                        u."Id",
                        u."Number",
                        u."Username",
                        u."AvatarSeed",
                        COALESCE(lp."Points", 0)::int AS "Points"
                    FROM "Users" u
                    LEFT JOIN live_points lp ON lp."UserId" = u."Id"
                    WHERE lower(u."Username") LIKE {pattern} ESCAPE '\' OR u."Number" = {number}
                    ORDER BY lower(u."Username")
                    LIMIT {MaxPlayerSearchResults}
                    """
                )
                .ToListAsync(ct)
            : await db
                .Database.SqlQuery<PlayerRow>(
                    $"""
                    WITH live_points AS (
                        SELECT "UserId", SUM("Amount")::int AS "Points"
                        FROM "QuestAwards"
                        WHERE "CancelledAt" IS NULL
                        GROUP BY "UserId"
                    )
                    SELECT
                        u."Id",
                        u."Number",
                        u."Username",
                        u."AvatarSeed",
                        COALESCE(lp."Points", 0)::int AS "Points"
                    FROM "Users" u
                    LEFT JOIN live_points lp ON lp."UserId" = u."Id"
                    WHERE lower(u."Username") LIKE {pattern} ESCAPE '\'
                    ORDER BY lower(u."Username")
                    LIMIT {MaxPlayerSearchResults}
                    """
                )
                .ToListAsync(ct);

        var players = rows.Select(r => new QuestPlayerDto(
                r.Id,
                r.Number,
                r.Username,
                r.AvatarSeed,
                r.Points
            ))
            .ToList();
        return new FindQuestPlayersOutput(players);
    }

    public async Task<QuestPlayerDto> GetPlayerAsync(int number, CancellationToken ct)
    {
        if (number is < UserEntity.MinGeneratedNumber or > UserEntity.MaxGeneratedNumber)
        {
            throw new InputValidationException([
                new ValidationErrorDetail(
                    ["path", "number"],
                    "value_error",
                    new Dictionary<string, object>(StringComparer.Ordinal)
                ),
            ]);
        }

        await GetEnabledSettingsAsync(ct);

        var row = await db
            .Database.SqlQuery<PlayerRow>(
                $"""
                WITH live_points AS (
                    SELECT "UserId", SUM("Amount")::int AS "Points"
                    FROM "QuestAwards"
                    WHERE "CancelledAt" IS NULL
                    GROUP BY "UserId"
                )
                SELECT
                    u."Id",
                    u."Number",
                    u."Username",
                    u."AvatarSeed",
                    COALESCE(lp."Points", 0)::int AS "Points"
                FROM "Users" u
                LEFT JOIN live_points lp ON lp."UserId" = u."Id"
                WHERE u."Number" = {number}
                """
            )
            .SingleOrDefaultAsync(ct)
            ?? throw new NotFoundException(ErrorCodes.UserNotFound);

        return new QuestPlayerDto(row.Id, row.Number, row.Username, row.AvatarSeed, row.Points);
    }

    public async Task<AwardQuestPointsOutput> AwardPointsAsync(
        AwardQuestPointsInput input,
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
        return new AwardQuestPointsOutput(award.Id);
    }

    public async Task<ListQuestAwardsOutput> ListAwardsAsync(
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
                User = new UserRefDto(a.User!.Id, a.User.Username),
                AwardedBy = a.Awarder == null
                    ? null
                    : new UserRefDto(a.Awarder.Id, a.Awarder.Username),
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
                return new QuestAwardItemDto(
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

        return new ListQuestAwardsOutput(items, nextCursor);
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

    private AwardQuestPointsOutput VerifyReplay(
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
        return new AwardQuestPointsOutput(existing.Id);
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

    private async Task<AppSettingsEntity> GetEnabledSettingsAsync(CancellationToken ct)
    {
        var settings = await db
            .AppSettings.AsNoTracking()
            .SingleOrDefaultAsync(s => s.Id == AppSettingsEntity.SingletonId, ct)
            ?? throw new NotFoundException(ErrorCodes.AppSettingsNotFound);
        if (!settings.QuestEnabled)
        {
            throw new AccessDeniedException(ErrorCodes.QuestDisabled);
        }

        return settings;
    }

    private static string EscapePrefixLike(string value) =>
        value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal) + "%";
}
