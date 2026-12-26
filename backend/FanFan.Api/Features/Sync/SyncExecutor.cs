using FanFan.Api.Common;
using FanFan.Api.Configuration;
using FanFan.Api.Data;
using FanFan.Api.Features.Tickets;
using FanFan.Api.Features.Voting;
using Microsoft.Extensions.Options;
using Npgsql;

namespace FanFan.Api.Features.Sync;

public enum SyncOutcome
{
    Finished,
    Failed,
    Skipped,
}

public sealed partial class SyncExecutor(
    SyncRunTracker tracker,
    TicketImportService ticketImporter,
    CosplayImportService cosplayImporter,
    IOptions<FanFanOptions> options,
    ILogger<SyncExecutor> logger
)
{
    private const string VoteConflictError =
        "После переноса участника у одного зрителя было бы два голоса в одной номинации. "
        + "Проверь номинации в Cosplay2. Голоса сохранены.";

    [LoggerMessage(1, LogLevel.Error, "Sync {RunId} failed for {Source}")]
    private static partial void LogSyncFailed(
        ILogger logger,
        Guid runId,
        SyncSource source,
        Exception exception
    );

    public async Task<SyncOutcome> ExecuteAsync(
        SyncSource source,
        Guid? runId,
        Guid? actorId,
        CancellationToken ct
    )
    {
        await using var active = await tracker.StartAsync(source, runId, actorId, ct);
        if (active is null)
        {
            return SyncOutcome.Skipped;
        }

        string? result;
        try
        {
            result = await ImportAsync(source, active.Id, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            if (runId is null)
            {
                // A direct CLI invocation has no durable command to retry.
                await active.FailAsync(SyncRunTracker.StaleRunError, CancellationToken.None);
            }
            throw;
        }
        catch (ConflictException ex) when (ex.Code == ErrorCodes.AlreadyVotedInThisNomination)
        {
            await active.FailAsync(VoteConflictError, CancellationToken.None);
            return SyncOutcome.Failed;
        }
        // Let Wolverine retry a transient database failure against the same run.
        catch (Exception ex) when (runId is null || !IsTransientDatabaseError(ex))
        {
            LogSyncFailed(logger, active.Id, source, ex);
            await active.FailAsync(SyncRunTracker.SyncFailedError, CancellationToken.None);
            return SyncOutcome.Failed;
        }
        if (result is null)
        {
            await active.FailAsync(SyncRunTracker.UnavailableSourceError, ct);
            return SyncOutcome.Failed;
        }
        await active.FinishAsync(result, CancellationToken.None);
        return SyncOutcome.Finished;
    }

    private static bool IsTransientDatabaseError(Exception ex) =>
        ex is NpgsqlException { IsTransient: true }
        || ex.InnerException is NpgsqlException { IsTransient: true };

    private async Task<string?> ImportAsync(SyncSource source, Guid id, CancellationToken ct)
    {
        if (source == SyncSource.Tcloud && options.Value.Tcloud.IsConfigured)
        {
            var output = await ticketImporter.SyncAllAsync(ct, id);
            return $"Новых билетов: {output.NewTicketsCount}, возвратов: {output.RevokedTicketsCount}";
        }
        if (source == SyncSource.Cosplay2 && options.Value.Cosplay2.IsConfigured)
        {
            var output = await cosplayImporter.SyncAllAsync(ct);
            return $"Номинаций: {output.NominationsCount}, участников: {output.ParticipantsCount}";
        }
        return null;
    }
}
