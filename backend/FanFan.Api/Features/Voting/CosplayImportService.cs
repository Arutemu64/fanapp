using FanFan.Api.Common;
using FanFan.Api.Data;
using FanFan.Api.Integrations.Cosplay2;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FanFan.Api.Features.Voting;

public sealed record SyncCosplayOutput(int NominationsCount, int ParticipantsCount);

public sealed partial class CosplayImportService(
    FanFanDbContext db,
    ICosplay2Client cosplay2,
    TimeProvider clock,
    ILogger<CosplayImportService> logger
)
{
    private const string DeferConstraintsSql = """
        SET CONSTRAINTS
            "UQ_Nominations_Code",
            "UQ_Nominations_Title",
            "UQ_Participants_NominationId_VotingNumber",
            "UQ_Votes_UserId_NominationId"
        DEFERRED
        """;

    private const string CheckConstraintsSql = """
        SET CONSTRAINTS
            "UQ_Nominations_Code",
            "UQ_Nominations_Title",
            "UQ_Participants_NominationId_VotingNumber",
            "UQ_Votes_UserId_NominationId"
        IMMEDIATE
        """;

    [LoggerMessage(
        1,
        LogLevel.Information,
        "Nomination {NominationId} added for Cosplay2 ID {Cosplay2Id}"
    )]
    private static partial void LogNominationAdded(
        ILogger logger,
        Guid nominationId,
        int cosplay2Id
    );

    [LoggerMessage(2, LogLevel.Information, "Nomination updated for Cosplay2 ID {Cosplay2Id}")]
    private static partial void LogNominationUpdated(ILogger logger, int cosplay2Id);

    [LoggerMessage(
        3,
        LogLevel.Information,
        "Participant {ParticipantId} added for Cosplay2 ID {Cosplay2Id}"
    )]
    private static partial void LogParticipantAdded(
        ILogger logger,
        Guid participantId,
        int cosplay2Id
    );

    [LoggerMessage(4, LogLevel.Information, "Participant updated for Cosplay2 ID {Cosplay2Id}")]
    private static partial void LogParticipantUpdated(ILogger logger, int cosplay2Id);

    [LoggerMessage(
        5,
        LogLevel.Warning,
        "Cosplay2 returned no participants, skipping participant cleanup"
    )]
    private static partial void LogEmptyParticipants(ILogger logger);

    public async Task<SyncCosplayOutput> SyncAllAsync(CancellationToken ct)
    {
        var nominations = await cosplay2.FetchNominationsAsync(ct);
        var participants = await cosplay2.FetchParticipantsAsync(ct);
        ValidateSnapshot(nominations, participants);

        var nominationIds = nominations.Select(n => n.ExternalId).ToList();
        var participantIds = participants.Select(p => p.ExternalId).ToList();
        var now = clock.GetUtcNow();

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlRawAsync(DeferConstraintsSql, ct);

        var nominationIdsByExternal = new Dictionary<int, Guid>(nominations.Count);
        foreach (var external in nominations)
        {
            nominationIdsByExternal[external.ExternalId] = await UpsertNominationAsync(
                external,
                now,
                ct
            );
        }

        foreach (var external in participants)
        {
            var nominationId = nominationIdsByExternal[external.NominationExternalId];
            await UpsertParticipantAsync(external, nominationId, now, ct);
        }

        if (participants.Count > 0)
        {
            await db
                .Participants.Where(p => !participantIds.Contains(p.Cosplay2Id))
                .ExecuteDeleteAsync(ct);
        }
        else
        {
            LogEmptyParticipants(logger);
        }

        if (nominations.Count > 0)
        {
            await db
                .Nominations.Where(n =>
                    !nominationIds.Contains(n.Cosplay2Id) && !n.Participants.Any()
                )
                .ExecuteDeleteAsync(ct);
        }

        try
        {
            await db.Database.ExecuteSqlRawAsync(CheckConstraintsSql, ct);
        }
        catch (PostgresException ex)
            when (ex.SqlState == PostgresErrorCodes.UniqueViolation
                && string.Equals(
                    ex.ConstraintName,
                    "UQ_Votes_UserId_NominationId",
                    StringComparison.OrdinalIgnoreCase
                )
            )
        {
            throw new ConflictException(ErrorCodes.AlreadyVotedInThisNomination);
        }

        await tx.CommitAsync(ct);

        return new SyncCosplayOutput(nominations.Count, participants.Count);
    }

    private static void ValidateSnapshot(
        IReadOnlyList<ExternalNomination> nominations,
        IReadOnlyList<ExternalParticipant> participants
    )
    {
        var nominationIds = new HashSet<int>(nominations.Count);
        foreach (var nomination in nominations)
        {
            if (!nominationIds.Add(nomination.ExternalId))
            {
                throw new InvalidOperationException(
                    "Inconsistent Cosplay2 nomination or participant snapshot"
                );
            }
        }

        var participantIds = new HashSet<int>(participants.Count);
        foreach (var participant in participants)
        {
            if (
                !participantIds.Add(participant.ExternalId)
                || !nominationIds.Contains(participant.NominationExternalId)
            )
            {
                throw new InvalidOperationException(
                    "Inconsistent Cosplay2 nomination or participant snapshot"
                );
            }
        }
    }

    private async Task<Guid> UpsertNominationAsync(
        ExternalNomination external,
        DateTimeOffset now,
        CancellationToken ct
    )
    {
        var existing = await db
            .Nominations.FromSql(
                $"SELECT * FROM \"Nominations\" WHERE \"Cosplay2Id\" = {external.ExternalId} FOR UPDATE"
            )
            .SingleOrDefaultAsync(ct);
        if (existing is not null)
        {
            existing.Code = external.Code;
            existing.Title = external.Title;
            existing.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
            LogNominationUpdated(logger, external.ExternalId);
            return existing.Id;
        }

        var nomination = new NominationEntity
        {
            Id = Guid.CreateVersion7(),
            Cosplay2Id = external.ExternalId,
            Code = external.Code,
            Title = external.Title,
            IsVotable = false,
            UpdatedAt = now,
        };
        db.Nominations.Add(nomination);
        await db.SaveChangesAsync(ct);
        LogNominationAdded(logger, nomination.Id, external.ExternalId);
        return nomination.Id;
    }

    private async Task UpsertParticipantAsync(
        ExternalParticipant external,
        Guid nominationId,
        DateTimeOffset now,
        CancellationToken ct
    )
    {
        var existing = await db
            .Participants.FromSql(
                $"SELECT * FROM \"Participants\" WHERE \"Cosplay2Id\" = {external.ExternalId} FOR UPDATE"
            )
            .AsNoTracking()
            .Select(p => new { p.Id })
            .SingleOrDefaultAsync(ct);
        if (existing is not null)
        {
            try
            {
                // Single UPDATE so FK_Votes_Participant_Nomination moves votes atomically in PostgreSQL.
                await db
                    .Participants.Where(p => p.Id == existing.Id)
                    .ExecuteUpdateAsync(
                        s =>
                            s.SetProperty(p => p.Title, external.VotingTitle)
                                .SetProperty(p => p.NominationId, nominationId)
                                .SetProperty(p => p.VotingNumber, external.VotingNumber)
                                .SetProperty(p => p.UpdatedAt, now),
                        ct
                    );
            }
            catch (PostgresException ex)
                when (ex.SqlState == PostgresErrorCodes.UniqueViolation
                    && string.Equals(
                        ex.ConstraintName,
                        "UQ_Votes_UserId_NominationId",
                        StringComparison.OrdinalIgnoreCase
                    )
                )
            {
                throw new ConflictException(ErrorCodes.AlreadyVotedInThisNomination);
            }

            LogParticipantUpdated(logger, external.ExternalId);
            return;
        }

        var participant = new ParticipantEntity
        {
            Id = Guid.CreateVersion7(),
            Cosplay2Id = external.ExternalId,
            Title = external.VotingTitle,
            NominationId = nominationId,
            VotingNumber = external.VotingNumber,
            UpdatedAt = now,
        };
        db.Participants.Add(participant);
        await db.SaveChangesAsync(ct);
        LogParticipantAdded(logger, participant.Id, external.ExternalId);
    }
}
