using FanFan.Api.Common;
using FanFan.Api.Common.Identity;
using FanFan.Api.Configuration;
using FanFan.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using Wolverine.EntityFrameworkCore;

namespace FanFan.Api.Features.Sync;

public sealed partial class SyncService(
    FanFanDbContext db,
    IDbContextOutbox<FanFanDbContext> outbox,
    CurrentUserProvider currentUser,
    SyncRunTracker tracker,
    IOptions<FanFanOptions> options,
    TimeProvider clock,
    ILogger<SyncService> logger
)
{
    private const int RecentRunCount = 10;

    [LoggerMessage(
        1,
        LogLevel.Information,
        "Queued {Trigger} sync {RunId} for {Source} by {ActorId}"
    )]
    private static partial void LogRequested(
        ILogger logger,
        SyncTrigger? trigger,
        Guid runId,
        SyncSource source,
        Guid? actorId
    );

    public async Task<ListSyncSourcesResponse> ListSourcesAsync(CancellationToken ct)
    {
        var items = new List<SyncSourceStatusResponse>();
        foreach (var source in SyncSourcesCatalog.All)
        {
            var runs = db.SyncRuns.AsNoTracking().Where(r => r.Source == source);
            var recent = await runs.OrderByDescending(r => r.CreatedAt)
                .ThenByDescending(r => r.Id)
                .Take(RecentRunCount)
                .Select(r => SyncRunResponse.From(r))
                .ToListAsync(ct);
            var success = await runs.Where(r => r.Status == SyncRunStatus.Finished)
                .MaxAsync(r => r.FinishedAt, ct);
            items.Add(
                new(source, IsSourceAvailable(source), recent.FirstOrDefault(), success, recent)
            );
        }
        return new ListSyncSourcesResponse(items);
    }

    public async Task<SyncRunResponse> GetRunAsync(Guid id, CancellationToken ct)
    {
        var run = await db.SyncRuns.AsNoTracking().SingleOrDefaultAsync(r => r.Id == id, ct)
            ?? throw new NotFoundException(ErrorCodes.SyncRunNotFound);
        return SyncRunResponse.From(run);
    }

    public async Task<SyncRunResponse> RequestSyncAsync(
        SyncSource source,
        Guid? requestId,
        CancellationToken ct
    )
    {
        var actor = currentUser.RequireId();
        if (requestId == Guid.Empty)
        {
            throw new InputValidationException("requestId");
        }
        var id = requestId ?? Guid.CreateVersion7();
        if (requestId.HasValue && await FindRequestAsync(id, source, actor, ct) is { } existing)
        {
            return existing;
        }
        if (!IsSourceAvailable(source))
        {
            throw new ConflictException(ErrorCodes.SyncUnavailable);
        }
        var run = await EnqueueAsync(id, source, actor, ct);
        if (run is not null)
        {
            return run;
        }

        // Two copies of the same request can race before either transaction commits.
        if (await FindRequestAsync(id, source, actor, ct) is { } duplicate)
        {
            return duplicate;
        }
        var active = await db
            .SyncRuns.Where(r => r.Source == source && r.FinishedAt == null)
            .Select(r => (Guid?)r.Id)
            .SingleOrDefaultAsync(ct);
        throw new ConflictException(
            ErrorCodes.SyncAlreadyRunning,
            new Dictionary<string, object?>(StringComparer.Ordinal) { ["runId"] = active }
        );
    }

    private async Task<SyncRunResponse?> FindRequestAsync(
        Guid id,
        SyncSource source,
        Guid actor,
        CancellationToken ct
    )
    {
        var run = await db.SyncRuns.AsNoTracking().SingleOrDefaultAsync(r => r.Id == id, ct);
        if (run is null)
        {
            return null;
        }
        if (run.Source != source || run.ByUserId != actor || run.Trigger != SyncTrigger.Manual)
        {
            throw new ConflictException(ErrorCodes.SyncRequestConflict);
        }
        return SyncRunResponse.From(run);
    }

    internal async Task ScheduleAsync(SyncSource source, Guid occurrenceId, CancellationToken ct)
    {
        if (IsSourceAvailable(source))
        {
            await EnqueueAsync(occurrenceId, source, null, ct);
        }
    }

    private async Task<SyncRunResponse?> EnqueueAsync(
        Guid id,
        SyncSource source,
        Guid? actor,
        CancellationToken ct
    )
    {
        await tracker.ReapStaleAsync(source, ct);
        var now = clock.GetUtcNow();
        var run = new SyncRunEntity
        {
            Id = id,
            Source = source,
            Trigger = actor.HasValue ? SyncTrigger.Manual : SyncTrigger.Scheduled,
            ByUserId = actor,
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.SyncRuns.Add(run);
        await outbox.PublishAsync(new RunSyncCommand(id, source));
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex)
            when (ex.InnerException
                    is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }
            )
        {
            return null;
        }

        LogRequested(logger, run.Trigger, id, source, actor);
        await outbox.FlushOutgoingMessagesAsync();
        return SyncRunResponse.From(run);
    }

    private bool IsSourceAvailable(SyncSource source) =>
        source switch
        {
            SyncSource.Tcloud => options.Value.Tcloud.IsConfigured,
            SyncSource.Cosplay2 => options.Value.Cosplay2.IsConfigured,
            _ => false,
        };
}
