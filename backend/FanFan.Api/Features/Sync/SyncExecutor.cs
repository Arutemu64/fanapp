using FanFan.Api.Common;
using FanFan.Api.Configuration;
using FanFan.Api.Data;
using FanFan.Api.Features.Tickets;
using FanFan.Api.Features.Voting;
using Microsoft.Extensions.Options;

namespace FanFan.Api.Features.Sync;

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

    [LoggerMessage(1, LogLevel.Error, "TicketsCloud sync {RunId} failed")]
    private static partial void LogTicketsSyncFailed(
        ILogger logger,
        Guid runId,
        Exception exception
    );

    [LoggerMessage(2, LogLevel.Error, "Cosplay2 sync {RunId} failed")]
    private static partial void LogCosplaySyncFailed(
        ILogger logger,
        Guid runId,
        Exception exception
    );

    public async Task<bool> ExecuteTicketsSyncAsync(
        Guid? runId,
        Guid? actorId,
        CancellationToken ct
    )
    {
        await using var active = await tracker.StartAsync(SyncSource.Tcloud, runId, actorId, ct);
        if (active is null)
        {
            return true;
        }

        if (!options.Value.Tcloud.IsConfigured)
        {
            await active.FailAsync(SyncRunTracker.UnavailableSourceError, ct);
            return false;
        }

        try
        {
            var output = await ticketImporter.SyncAllAsync(ct);
            await active.FinishAsync(
                $"Новых билетов: {output.NewTicketsCount}, возвратов: {output.RevokedTicketsCount}",
                ct
            );
            return true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            LogTicketsSyncFailed(logger, active.Id, ex);
            await active.FailAsync(SyncRunTracker.SyncFailedError, CancellationToken.None);
            return false;
        }
    }

    public async Task<bool> ExecuteCosplaySyncAsync(
        Guid? runId,
        Guid? actorId,
        CancellationToken ct
    )
    {
        await using var active = await tracker.StartAsync(SyncSource.Cosplay2, runId, actorId, ct);
        if (active is null)
        {
            return true;
        }

        if (!options.Value.Cosplay2.IsConfigured)
        {
            await active.FailAsync(SyncRunTracker.UnavailableSourceError, ct);
            return false;
        }

        try
        {
            var output = await cosplayImporter.SyncAllAsync(ct);
            await active.FinishAsync(
                $"Номинаций: {output.NominationsCount}, участников: {output.ParticipantsCount}",
                ct
            );
            return true;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (ConflictException ex) when (ex.Code == ErrorCodes.AlreadyVotedInThisNomination)
        {
            await active.FailAsync(VoteConflictError, CancellationToken.None);
            return false;
        }
        catch (Exception ex)
        {
            LogCosplaySyncFailed(logger, active.Id, ex);
            await active.FailAsync(SyncRunTracker.SyncFailedError, CancellationToken.None);
            return false;
        }
    }
}
