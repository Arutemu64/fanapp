using FanFan.Api.Common;
using FanFan.Api.Common.Identity;
using FanFan.Api.Data;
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

    public async Task<GetVotingStatusResponse> GetStatusAsync(CancellationToken ct)
    {
        var userId = currentUser.Id;
        var settings = await GetSettingsAsync(ct);
        if (userId is null)
        {
            return new GetVotingStatusResponse(
                CanVote: false,
                VotingStatus.NotAuthenticated,
                settings.VotingStartsAt,
                settings.VotingEndsAt
            );
        }

        var status = await ComputeStatusAsync(userId.Value, settings, ct);
        return new GetVotingStatusResponse(
            status == VotingStatus.Open,
            status,
            settings.VotingStartsAt,
            settings.VotingEndsAt
        );
    }

    public async Task<ListVotingNominationsResponse> ListNominationsAsync(CancellationToken ct)
    {
        var userId = currentUser.Id;
        var nominations = await QueryVotableNominationsAsync(nominationCode: null, userId, ct);
        return new ListVotingNominationsResponse(nominations);
    }

    public async Task<GetVotingNominationResponse> GetNominationAsync(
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
            .Select(p => new ParticipantFullResponse(
                p.Id,
                p.Title,
                p.VotingNumber,
                p.VotesCount,
                p.UserVoteId is { } voteId ? new ParticipantVoteResponse(voteId) : null
            ))
            .ToList();

        return new GetVotingNominationResponse(
            nomination.Id,
            nomination.Code,
            nomination.Title,
            nomination.WorksUrl,
            nomination.ParticipantsCount,
            nomination.UserVote,
            participantDtos
        );
    }

    public async Task<AddVoteResponse> AddVoteAsync(AddVoteRequest input, CancellationToken ct)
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
        return new AddVoteResponse(vote.Id);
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

    public async Task SetTimeRangeAsync(SetVotingTimeRangeRequest input, CancellationToken ct)
    {
        var actorId = currentUser.RequireId();
        var start = input.VotingStartsAt?.ToUniversalTime();
        var end = input.VotingEndsAt?.ToUniversalTime();

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var settings = await db
            .FestivalSettings.FromSql(
                $"SELECT * FROM app_settings WHERE id = {FestivalSettingsEntity.SingletonId} FOR UPDATE"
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

    private async Task<List<NominationVotingResponse>> QueryVotableNominationsAsync(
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

        return rows.Select(n => new NominationVotingResponse(
                n.Id,
                n.Code,
                n.Title,
                n.WorksUrl,
                n.ParticipantsCount,
                n.UserVote is null
                    ? null
                    : new NominationVoteResponse(n.UserVote.Id, n.UserVote.ParticipantId)
            ))
            .ToList();
    }

    private async Task<FestivalSettingsEntity> GetSettingsAsync(CancellationToken ct) =>
        await db
            .FestivalSettings.AsNoTracking()
            .SingleOrDefaultAsync(s => s.Id == FestivalSettingsEntity.SingletonId, ct)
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
        FestivalSettingsEntity settings,
        CancellationToken ct
    )
    {
        var hasTicket = await db.Tickets.AsNoTracking().AnyAsync(t => t.UsedByUserId == userId, ct);
        return EvaluateStatus(hasTicket, settings);
    }

    private VotingStatus EvaluateStatus(bool hasTicket, FestivalSettingsEntity settings)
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
