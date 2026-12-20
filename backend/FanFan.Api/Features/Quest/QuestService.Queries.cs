using System.Globalization;
using FanFan.Api.Common;
using FanFan.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace FanFan.Api.Features.Quest;

public sealed partial class QuestService
{
    private const int LeaderboardSize = 10;
    private const int MaxPlayerSearchResults = 10;

    private sealed class LeaderboardRow
    {
        public int Rank { get; init; }

        public int Points { get; init; }

        public Guid Id { get; init; }

        public int Number { get; init; }

        public string Username { get; init; } = string.Empty;

        public string AvatarSeed { get; init; } = string.Empty;
    }

    public async Task<GetQuestResponse> GetQuestAsync(CancellationToken ct)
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

        var top = new List<LeaderboardEntryResponse>();
        LeaderboardEntryResponse? own = null;
        foreach (var row in rows)
        {
            var entry = new LeaderboardEntryResponse(
                row.Rank,
                new QuestPlayerResponse(
                    row.Id,
                    row.Number,
                    row.Username,
                    row.AvatarSeed,
                    row.Points
                )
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
            return new GetQuestResponse(0, null, top, null);
        }

        var ownEntry = own.Rank > LeaderboardSize ? own : null;
        return new GetQuestResponse(own.Player.Points, own.Rank, top, ownEntry);
    }

    public async Task<ListQuestHistoryResponse> ListHistoryAsync(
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
            .Select(a => new QuestHistoryItemResponse(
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

        return new ListQuestHistoryResponse(rows, nextCursor);
    }

    public async Task<FindQuestPlayersResponse> FindPlayersAsync(
        string rawQuery,
        CancellationToken ct
    )
    {
        if (string.IsNullOrEmpty(rawQuery) || rawQuery.Length > 64)
        {
            throw new InputValidationException([
                new ValidationErrorDetail(
                    ["query", "q"],
                    "invalid",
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

        var query = db.Users.AsNoTracking();
        if (numberFilter is { } number)
        {
            query = query.Where(u =>
                EF.Functions.Like(FanFanDbContext.Lower(u.Username), pattern, "\\")
                || u.Number == number
            );
        }
        else
        {
            query = query.Where(u =>
                EF.Functions.Like(FanFanDbContext.Lower(u.Username), pattern, "\\")
            );
        }

        var players = await query
            .OrderBy(u => FanFanDbContext.Lower(u.Username))
            .Take(MaxPlayerSearchResults)
            .Select(u => new QuestPlayerResponse(
                u.Id,
                u.Number,
                u.Username,
                u.AvatarSeed,
                db.QuestAwards.Where(a => a.UserId == u.Id && a.CancelledAt == null)
                    .Sum(a => (int?)a.Amount)
                    ?? 0
            ))
            .ToListAsync(ct);

        return new FindQuestPlayersResponse(players);
    }

    public async Task<QuestPlayerResponse> GetPlayerAsync(int number, CancellationToken ct)
    {
        if (number is < UserEntity.MinGeneratedNumber or > UserEntity.MaxGeneratedNumber)
        {
            throw new InputValidationException([
                new ValidationErrorDetail(
                    ["path", "number"],
                    "invalid",
                    new Dictionary<string, object>(StringComparer.Ordinal)
                ),
            ]);
        }

        await GetEnabledSettingsAsync(ct);

        return await db
            .Users.AsNoTracking()
            .Where(u => u.Number == number)
            .Select(u => new QuestPlayerResponse(
                u.Id,
                u.Number,
                u.Username,
                u.AvatarSeed,
                db.QuestAwards.Where(a => a.UserId == u.Id && a.CancelledAt == null)
                    .Sum(a => (int?)a.Amount)
                    ?? 0
            ))
            .SingleOrDefaultAsync(ct)
            ?? throw new NotFoundException(ErrorCodes.UserNotFound);
    }

    private static string EscapePrefixLike(string value) =>
        value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal) + "%";
}
