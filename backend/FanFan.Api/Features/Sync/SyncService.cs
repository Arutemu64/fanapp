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
    [LoggerMessage(
        1,
        LogLevel.Information,
        "Sync {RunId} requested for {Source} by user {ActorId}"
    )]
    private static partial void LogRequested(
        ILogger logger,
        Guid runId,
        string source,
        Guid actorId
    );

    public async Task<ListSyncSourcesResponse> ListSourcesAsync(CancellationToken ct)
    {
        var latestBySource = new Dictionary<SyncSource, SyncRunResponse>();
        foreach (var source in SyncSourcesCatalog.All)
        {
            var latest = await db
                .SyncRuns.AsNoTracking()
                .Where(r => r.Source == source)
                .OrderByDescending(r => r.CreatedAt)
                .ThenByDescending(r => r.Id)
                .Select(r => new SyncRunResponse(
                    r.Id,
                    r.Source,
                    r.Status,
                    r.StartedAt,
                    r.FinishedAt,
                    r.Result,
                    r.Error
                ))
                .FirstOrDefaultAsync(ct);
            if (latest is not null)
            {
                latestBySource[source] = latest;
            }
        }

        var items = SyncSourcesCatalog
            .All.Select(source => new SyncSourceStatusResponse(
                source,
                IsSourceAvailable(source),
                latestBySource.GetValueOrDefault(source)
            ))
            .ToList();
        return new ListSyncSourcesResponse(items);
    }

    public async Task<SyncRunResponse> RequestSyncAsync(SyncSource source, CancellationToken ct)
    {
        var actorId = currentUser.RequireId();
        await tracker.ReapStaleAsync(source, ct);

        var now = clock.GetUtcNow();
        var run = new SyncRunEntity
        {
            Id = Guid.CreateVersion7(),
            Source = source,
            Status = SyncRunStatus.Pending,
            ByUserId = actorId,
            CreatedAt = now,
            UpdatedAt = now,
        };

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        db.SyncRuns.Add(run);
        await outbox.PublishAsync(new RunSyncCommand(run.Id, source));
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
            throw new ConflictException(ErrorCodes.SyncAlreadyRunning);
        }

        await outbox.FlushOutgoingMessagesAsync();
        LogRequested(logger, run.Id, SyncSourcesCatalog.ToWireValue(source), actorId);
        return new SyncRunResponse(
            run.Id,
            run.Source,
            run.Status,
            run.StartedAt,
            run.FinishedAt,
            run.Result,
            run.Error
        );
    }

    private bool IsSourceAvailable(SyncSource source) =>
        source switch
        {
            SyncSource.Tcloud => options.Value.Tcloud.IsConfigured,
            SyncSource.Cosplay2 => options.Value.Cosplay2.IsConfigured,
            _ => false,
        };
}
