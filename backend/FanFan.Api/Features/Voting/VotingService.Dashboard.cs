using FanFan.Api.Common;
using FanFan.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace FanFan.Api.Features.Voting;

public sealed partial class VotingService
{
    private sealed class DashboardNominationRow
    {
        public Guid Id { get; init; }

        public string Code { get; init; } = string.Empty;

        public string Title { get; init; } = string.Empty;

        public bool IsVotable { get; init; }

        public int TotalVotes { get; init; }

        public Guid? LeaderId { get; init; }

        public string? LeaderTitle { get; init; }

        public int? LeaderVotesCount { get; init; }
    }

    private sealed class ContestWinnerRow
    {
        public Guid Id { get; init; }

        public string Username { get; init; } = string.Empty;

        public string Role { get; init; } = string.Empty;

        public int PoolSize { get; init; }
    }

    public async Task<GetVotingDashboardResponse> GetDashboardAsync(CancellationToken ct)
    {
        var settings = await GetSettingsAsync(ct);
        var rows = await db
            .Database.SqlQuery<DashboardNominationRow>(
                $"""
                WITH ranked AS (
                    SELECT
                        p."Id" AS "ParticipantId",
                        p."Title" AS "ParticipantTitle",
                        p."NominationId" AS "NominationId",
                        COUNT(v."Id")::int AS "VotesCount",
                        ROW_NUMBER() OVER (
                            PARTITION BY p."NominationId"
                            ORDER BY COUNT(v."Id") DESC, p."VotingNumber" ASC
                        ) AS "Rank"
                    FROM "Participants" p
                    LEFT JOIN "Votes" v ON v."ParticipantId" = p."Id"
                    GROUP BY p."Id"
                )
                SELECT
                    n."Id",
                    n."Code",
                    n."Title",
                    n."IsVotable",
                    (
                        SELECT COUNT(v."Id")::int
                        FROM "Votes" v
                        INNER JOIN "Participants" p ON v."ParticipantId" = p."Id"
                        WHERE p."NominationId" = n."Id"
                    ) AS "TotalVotes",
                    r."ParticipantId" AS "LeaderId",
                    r."ParticipantTitle" AS "LeaderTitle",
                    r."VotesCount" AS "LeaderVotesCount"
                FROM "Nominations" n
                LEFT JOIN ranked r ON r."NominationId" = n."Id" AND r."Rank" = 1
                ORDER BY n."Title"
                """
            )
            .ToListAsync(ct);

        var poolSize = await CountContestPoolAsync(ct);
        var nominations = rows.Select(row =>
            {
                ContenderResponse? leader = null;
                if (
                    row.LeaderId is { } leaderId
                    && row.LeaderVotesCount is > 0
                    && row.LeaderTitle is not null
                )
                {
                    leader = new ContenderResponse(
                        leaderId,
                        row.LeaderTitle,
                        row.LeaderVotesCount.Value
                    );
                }

                return new VotingDashboardNominationResponse(
                    row.Id,
                    row.Code,
                    row.Title,
                    row.IsVotable,
                    row.TotalVotes,
                    leader
                );
            })
            .ToList();

        return new GetVotingDashboardResponse(
            settings.VotingStartsAt,
            settings.VotingEndsAt,
            poolSize,
            nominations
        );
    }

    public async Task<DrawVotingContestWinnerResponse> DrawContestWinnerAsync(CancellationToken ct)
    {
        var row = await db
            .Database.SqlQuery<ContestWinnerRow>(
                $"""
                WITH votable AS (
                    SELECT COUNT(*)::int AS "Count"
                    FROM "Nominations"
                    WHERE "IsVotable" = true
                ),
                pool AS (
                    SELECT v."UserId"
                    FROM "Votes" v
                    INNER JOIN "Participants" p ON v."ParticipantId" = p."Id"
                    INNER JOIN "Nominations" n ON p."NominationId" = n."Id"
                    WHERE n."IsVotable" = true
                    GROUP BY v."UserId"
                    HAVING COUNT(DISTINCT p."NominationId") >= (SELECT "Count" FROM votable)
                )
                SELECT
                    u."Id",
                    u."Username",
                    u."Role",
                    COUNT(*) OVER()::int AS "PoolSize"
                FROM "Users" u
                INNER JOIN pool ON pool."UserId" = u."Id"
                ORDER BY random()
                LIMIT 1
                """
            )
            .FirstOrDefaultAsync(ct);

        if (row is null)
        {
            return new DrawVotingContestWinnerResponse(null, 0);
        }

        var role = UserRoles.TryParse(row.Role, out var parsed) ? parsed : UserRole.Visitor;
        return new DrawVotingContestWinnerResponse(
            new UserBaseResponse(row.Id, row.Username, role),
            row.PoolSize
        );
    }

    private async Task<int> CountContestPoolAsync(CancellationToken ct) =>
        await db
            .Database.SqlQuery<int>(
                $"""
                WITH votable AS (
                    SELECT COUNT(*)::int AS "Count"
                    FROM "Nominations"
                    WHERE "IsVotable" = true
                ),
                pool AS (
                    SELECT v."UserId"
                    FROM "Votes" v
                    INNER JOIN "Participants" p ON v."ParticipantId" = p."Id"
                    INNER JOIN "Nominations" n ON p."NominationId" = n."Id"
                    WHERE n."IsVotable" = true
                    GROUP BY v."UserId"
                    HAVING COUNT(DISTINCT p."NominationId") >= (SELECT "Count" FROM votable)
                )
                SELECT COUNT(*)::int AS "Value" FROM pool
                """
            )
            .SingleAsync(ct);
}
