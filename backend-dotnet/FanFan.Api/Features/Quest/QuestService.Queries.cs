using System.Globalization;
using FanFan.Api.Common;
using FanFan.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace FanFan.Api.Features.Quest;

public sealed partial class QuestService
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

    private static string EscapePrefixLike(string value) =>
        value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal) + "%";
}
