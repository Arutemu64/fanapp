using FanFan.Api.Common;
using FanFan.Api.Data;
using FanFan.Api.Features.Auth;
using FanFan.Api.Features.Realtime;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Wolverine.EntityFrameworkCore;

namespace FanFan.Api.Features.Voting;

public sealed partial class VotingService(
    FanFanDbContext db,
    IDbContextOutbox<FanFanDbContext> outbox,
    CurrentUserProvider currentUser,
    TimeProvider clock,
    ILogger<VotingService> logger
)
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

    [LoggerMessage(
        1,
        LogLevel.Information,
        "Vote {VoteId} added by {ActorId} for participant {ParticipantId}"
    )]
    private static partial void LogVoteAdded(
        ILogger logger,
        Guid voteId,
        Guid actorId,
        Guid participantId
    );

    [LoggerMessage(
        2,
        LogLevel.Information,
        "Vote {VoteId} cancelled by {ActorId} for participant {ParticipantId}"
    )]
    private static partial void LogVoteCancelled(
        ILogger logger,
        Guid voteId,
        Guid actorId,
        Guid participantId
    );

    [LoggerMessage(
        3,
        LogLevel.Information,
        "Nomination {NominationId} votable set to {IsVotable} by {ActorId}"
    )]
    private static partial void LogNominationVotableChanged(
        ILogger logger,
        Guid nominationId,
        bool isVotable,
        Guid actorId
    );

    [LoggerMessage(
        4,
        LogLevel.Information,
        "Voting time range updated to {Start} - {End} by {ActorId}"
    )]
    private static partial void LogVotingTimeRangeUpdated(
        ILogger logger,
        DateTimeOffset? start,
        DateTimeOffset? end,
        Guid actorId
    );

    public async Task<GetVotingStatusOutput> GetStatusAsync(CancellationToken ct)
    {
        var userId = currentUser.Id;
        var settings = await GetSettingsAsync(ct);
        if (userId is null)
        {
            return new GetVotingStatusOutput(
                false,
                VotingStatus.NotAuthenticated,
                settings.VotingStartsAt,
                settings.VotingEndsAt
            );
        }

        var status = await ComputeStatusAsync(userId.Value, settings, ct);
        return new GetVotingStatusOutput(
            status == VotingStatus.Open,
            status,
            settings.VotingStartsAt,
            settings.VotingEndsAt
        );
    }

    public async Task<ListVotingNominationsOutput> ListNominationsAsync(CancellationToken ct)
    {
        var userId = currentUser.Id;
        var nominations = await QueryVotableNominationsAsync(nominationCode: null, userId, ct);
        return new ListVotingNominationsOutput(nominations);
    }

    public async Task<GetVotingNominationOutput> GetNominationAsync(
        string nominationCode,
        CancellationToken ct
    )
    {
        var userId = currentUser.Id;
        var nominations = await QueryVotableNominationsAsync(nominationCode, userId, ct);
        var nomination = nominations.FirstOrDefault()
            ?? throw new NotFoundException(ErrorCodes.NominationNotFound);

        var participants = await db
            .Participants.AsNoTracking()
            .Where(p => p.NominationId == nomination.Id)
            .OrderBy(p => p.VotingNumber)
            .Select(p => new
            {
                p.Id,
                p.Title,
                p.VotingNumber,
                VotesCount = db.Votes.Count(v => v.ParticipantId == p.Id),
                UserVoteId = userId == null
                    ? (Guid?)null
                    : db
                        .Votes.Where(v => v.ParticipantId == p.Id && v.UserId == userId.Value)
                        .Select(v => (Guid?)v.Id)
                        .FirstOrDefault(),
            })
            .ToListAsync(ct);

        var participantDtos = participants
            .Select(p => new ParticipantFullDto(
                p.Id,
                p.Title,
                p.VotingNumber,
                p.VotesCount,
                p.UserVoteId is { } voteId ? new ParticipantVoteDto(voteId) : null
            ))
            .ToList();

        return new GetVotingNominationOutput(
            nomination.Id,
            nomination.Code,
            nomination.Title,
            nomination.WorksUrl,
            nomination.ParticipantsCount,
            nomination.UserVote,
            participantDtos
        );
    }

    public async Task<AddVoteOutput> AddVoteAsync(AddVoteInput input, CancellationToken ct)
    {
        var userId = currentUser.RequireId();

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Match TicketService.LinkAsync lock order (Users -> Tickets -> Votes) so FK checks on insert cannot deadlock.
        await db.Database.ExecuteSqlAsync(
            $"SELECT 1 FROM \"Users\" WHERE \"Id\" = {userId} FOR KEY SHARE",
            ct
        );
        // Lock the linked ticket until commit so UnlinkTicketAsync cannot release it and clear votes underneath this insert.
        await EnsureUserCanVoteLockedAsync(userId, ct);

        var participant = await db
            .Participants.FromSql(
                $"SELECT * FROM \"Participants\" WHERE \"Id\" = {input.ParticipantId} FOR UPDATE"
            )
            .SingleOrDefaultAsync(ct)
            ?? throw new NotFoundException(ErrorCodes.ParticipantNotFound);

        var nomination = await db
            .Nominations.AsNoTracking()
            .SingleOrDefaultAsync(n => n.Id == participant.NominationId, ct)
            ?? throw new NotFoundException(ErrorCodes.NominationNotFound);
        if (!nomination.IsVotable)
        {
            throw new AccessDeniedException(ErrorCodes.NominationNotVotable);
        }

        var existing = await db
            .Votes.FromSql(
                $"""
                SELECT * FROM "Votes"
                WHERE "NominationId" = {participant.NominationId} AND "UserId" = {userId}
                FOR UPDATE
                """
            )
            .AnyAsync(ct);
        if (existing)
        {
            throw new ConflictException(ErrorCodes.AlreadyVotedInThisNomination);
        }

        var vote = new VoteEntity
        {
            Id = Guid.CreateVersion7(),
            UserId = userId,
            ParticipantId = participant.Id,
            NominationId = participant.NominationId,
            CreatedAt = clock.GetUtcNow(),
        };
        db.Votes.Add(vote);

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
            throw new ConflictException(ErrorCodes.AlreadyVotedInThisNomination);
        }
        catch (DbUpdateException ex)
            when (ex.InnerException
                    is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation }
            )
        {
            throw new NotFoundException(ErrorCodes.ParticipantNotFound);
        }

        LogVoteAdded(logger, vote.Id, userId, participant.Id);
        return new AddVoteOutput(vote.Id);
    }

    public async Task CancelVoteAsync(Guid voteId, CancellationToken ct)
    {
        var userId = currentUser.RequireId();

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await EnsureUserCanVoteLockedAsync(userId, ct);

        var vote = await db
            .Votes.FromSql($"SELECT * FROM \"Votes\" WHERE \"Id\" = {voteId} FOR UPDATE")
            .SingleOrDefaultAsync(ct);
        if (vote is null || vote.UserId != userId)
        {
            throw new NotFoundException(ErrorCodes.VoteNotFound);
        }

        db.Votes.Remove(vote);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        LogVoteCancelled(logger, vote.Id, userId, vote.ParticipantId);
    }

    public async Task<GetVotingDashboardOutput> GetDashboardAsync(CancellationToken ct)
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
                ContenderDto? leader = null;
                if (
                    row.LeaderId is { } leaderId
                    && row.LeaderVotesCount is > 0
                    && row.LeaderTitle is not null
                )
                {
                    leader = new ContenderDto(
                        leaderId,
                        row.LeaderTitle,
                        row.LeaderVotesCount.Value
                    );
                }

                return new VotingDashboardNominationDto(
                    row.Id,
                    row.Code,
                    row.Title,
                    row.IsVotable,
                    row.TotalVotes,
                    leader
                );
            })
            .ToList();

        return new GetVotingDashboardOutput(
            settings.VotingStartsAt,
            settings.VotingEndsAt,
            poolSize,
            nominations
        );
    }

    public async Task SetTimeRangeAsync(SetVotingTimeRangeInput input, CancellationToken ct)
    {
        var actorId = currentUser.RequireId();
        var start = input.VotingStartsAt?.ToUniversalTime();
        var end = input.VotingEndsAt?.ToUniversalTime();

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var settings = await db
            .AppSettings.FromSql(
                $"SELECT * FROM app_settings WHERE id = {AppSettingsEntity.SingletonId} FOR UPDATE"
            )
            .SingleOrDefaultAsync(ct)
            ?? throw new NotFoundException(ErrorCodes.AppSettingsNotFound);

        if (settings.VotingStartsAt == start && settings.VotingEndsAt == end)
        {
            return;
        }

        if (start.HasValue != end.HasValue || (start.HasValue && end!.Value <= start.Value))
        {
            throw new ConstraintViolationException(ErrorCodes.InvalidVotingTimeRange);
        }

        settings.VotingStartsAt = start;
        settings.VotingEndsAt = end;
        settings.UpdatedAt = clock.GetUtcNow();

        await outbox.PublishAsync(new ConfigUpdated());
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        await outbox.FlushOutgoingMessagesAsync();

        LogVotingTimeRangeUpdated(logger, start, end, actorId);
    }

    public async Task SetNominationVotableAsync(
        Guid nominationId,
        bool isVotable,
        CancellationToken ct
    )
    {
        var actorId = currentUser.RequireId();

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var nomination = await db
            .Nominations.FromSql(
                $"SELECT * FROM \"Nominations\" WHERE \"Id\" = {nominationId} FOR UPDATE"
            )
            .SingleOrDefaultAsync(ct)
            ?? throw new NotFoundException(ErrorCodes.NominationNotFound);

        if (nomination.IsVotable == isVotable)
        {
            return;
        }

        nomination.IsVotable = isVotable;
        nomination.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        LogNominationVotableChanged(logger, nominationId, isVotable, actorId);
    }

    public async Task<DrawVotingContestWinnerOutput> DrawContestWinnerAsync(CancellationToken ct)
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
            return new DrawVotingContestWinnerOutput(null, 0);
        }

        var role = UserRoles.TryParse(row.Role, out var parsed) ? parsed : UserRole.Visitor;
        return new DrawVotingContestWinnerOutput(
            new UserBaseDto(row.Id, row.Username, role),
            row.PoolSize
        );
    }

    private async Task<List<NominationVotingDto>> QueryVotableNominationsAsync(
        string? nominationCode,
        Guid? userId,
        CancellationToken ct
    )
    {
        var query = db.Nominations.AsNoTracking().Where(n => n.IsVotable);
        if (nominationCode is not null)
        {
            query = query.Where(n => n.Code == nominationCode);
        }

        var rows = await query
            .OrderBy(n => n.Title)
            .Select(n => new
            {
                n.Id,
                n.Code,
                n.Title,
                n.WorksUrl,
                ParticipantsCount = n.Participants.Count,
                UserVote = userId == null
                    ? null
                    : db
                        .Votes.Where(v => v.UserId == userId.Value && v.NominationId == n.Id)
                        .Select(v => new { v.Id, v.ParticipantId })
                        .FirstOrDefault(),
            })
            .ToListAsync(ct);

        return rows.Select(n => new NominationVotingDto(
                n.Id,
                n.Code,
                n.Title,
                n.WorksUrl,
                n.ParticipantsCount,
                n.UserVote is null
                    ? null
                    : new NominationVoteDto(n.UserVote.Id, n.UserVote.ParticipantId)
            ))
            .ToList();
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

    private async Task<AppSettingsEntity> GetSettingsAsync(CancellationToken ct) =>
        await db
            .AppSettings.AsNoTracking()
            .SingleOrDefaultAsync(s => s.Id == AppSettingsEntity.SingletonId, ct)
        ?? throw new NotFoundException(ErrorCodes.AppSettingsNotFound);

    private async Task EnsureUserCanVoteLockedAsync(Guid userId, CancellationToken ct)
    {
        var settings = await GetSettingsAsync(ct);
        var ticket = await db
            .Tickets.FromSql(
                $"SELECT * FROM \"Tickets\" WHERE \"UsedByUserId\" = {userId} FOR UPDATE"
            )
            .SingleOrDefaultAsync(ct);
        var status = EvaluateStatus(ticket is not null, settings);
        if (status == VotingStatus.NoTicket)
        {
            throw new AccessDeniedException(ErrorCodes.VotingTicketRequired);
        }

        if (status == VotingStatus.Disabled)
        {
            throw new AccessDeniedException(ErrorCodes.VotingDisabled);
        }
    }

    private async Task<VotingStatus> ComputeStatusAsync(
        Guid userId,
        AppSettingsEntity settings,
        CancellationToken ct
    )
    {
        var hasTicket = await db.Tickets.AsNoTracking().AnyAsync(t => t.UsedByUserId == userId, ct);
        return EvaluateStatus(hasTicket, settings);
    }

    private VotingStatus EvaluateStatus(bool hasTicket, AppSettingsEntity settings)
    {
        if (!hasTicket)
        {
            return VotingStatus.NoTicket;
        }

        if (settings.VotingStartsAt is not { } start || settings.VotingEndsAt is not { } end)
        {
            return VotingStatus.Disabled;
        }

        var now = clock.GetUtcNow();
        return start <= now && now < end ? VotingStatus.Open : VotingStatus.Disabled;
    }
}
