using FanFan.Api.Common;
using FanFan.Api.Data;
using Medallion.Threading.Postgres;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Wolverine.EntityFrameworkCore;

namespace FanFan.Api.Features.Sync;

public sealed partial class SyncRunTracker(
    NpgsqlDataSource dataSource,
    IServiceScopeFactory scopes,
    TimeProvider clock,
    ILogger<SyncRunTracker> logger
)
{
    public static readonly TimeSpan StaleRunTimeout = TimeSpan.FromMinutes(30);
    public const string StaleRunError = "Синхронизация прервалась — процесс не ответил вовремя";
    public const string SyncFailedError = "Не удалось синхронизировать — попробуй ещё раз позже";
    public const string UnavailableSourceError = "Источник синхронизации ещё не настроен";
    private const string NotifySignal = """{"event":"sync_run_updated"}""";

    [LoggerMessage(1, LogLevel.Warning, "Reaped {Count} stale sync runs for {Source}")]
    private static partial void LogReaped(ILogger logger, string source, int count);

    [LoggerMessage(2, LogLevel.Information, "Sync already running for {Source}, skipping trigger")]
    private static partial void LogAlreadyRunning(ILogger logger, string source);

    [LoggerMessage(3, LogLevel.Information, "Sync {RunId} finished for {Source}")]
    private static partial void LogFinished(ILogger logger, Guid runId, string source);

    [LoggerMessage(4, LogLevel.Warning, "Sync {RunId} failed for {Source}")]
    private static partial void LogFailed(ILogger logger, Guid runId, string source);

    [LoggerMessage(5, LogLevel.Warning, "Could not signal a sync status change")]
    private static partial void LogSignalFailed(ILogger logger, Exception exception);

    public async Task AbandonAsync(RunSyncCommand command)
    {
        await using var guard = await TryAcquireLockAsync(command.Source, CancellationToken.None);
        // A duplicate may exhaust its retries while another worker still owns the run.
        await CompleteAsync(
            command.SyncRunId,
            command.Source,
            null,
            SyncFailedError,
            guard is null,
            CancellationToken.None
        );
    }

    public async Task ReapStaleAsync(SyncSource source, CancellationToken ct)
    {
        await using var lockHandle = await TryAcquireLockAsync(source, ct);
        if (lockHandle is null)
        {
            return;
        }

        await ReapStaleHoldingLockAsync(source, ct);

        // A delayed command is still valid. Reissue its ID if dispatch was interrupted.
        await using var scope = scopes.CreateAsyncScope();
        var outbox = scope.ServiceProvider.GetRequiredService<IDbContextOutbox<FanFanDbContext>>();
        var now = clock.GetUtcNow();
        var cutoff = now - StaleRunTimeout;
        var pending = await outbox.DbContext.SyncRuns.SingleOrDefaultAsync(
            r =>
                r.Source == source
                && r.FinishedAt == null
                && r.Status == SyncRunStatus.Pending
                && r.UpdatedAt < cutoff,
            ct
        );
        if (pending is not null)
        {
            pending.UpdatedAt = now;
            await outbox.PublishAsync(new RunSyncCommand(pending.Id, source));
            await outbox.SaveChangesAndFlushMessagesAsync(ct);
        }
    }

    public async Task<ActiveSyncRun?> StartAsync(
        SyncSource source,
        Guid? runId,
        Guid? byUserId,
        CancellationToken ct
    )
    {
        var lockHandle = await TryAcquireLockAsync(source, ct);
        if (lockHandle is null)
        {
            if (runId is null)
            {
                LogAlreadyRunning(logger, SyncSourcesCatalog.ToWireValue(source));
                return null;
            }

            throw new ConflictException(ErrorCodes.SyncAlreadyRunning);
        }

        var started = false;
        try
        {
            if (runId is null)
            {
                await ReapStaleHoldingLockAsync(source, ct);
            }
            var activeId = await CreateOrClaimRunAsync(source, runId, byUserId, ct);
            if (activeId is null)
            {
                return null;
            }

            started = true;
            return new ActiveSyncRun(this, lockHandle, activeId.Value, source);
        }
        finally
        {
            if (!started)
            {
                await lockHandle.DisposeAsync();
            }
        }
    }

    private async Task ReapStaleHoldingLockAsync(SyncSource source, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var cutoff = now - StaleRunTimeout;

        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        var reaped = await db
            .SyncRuns.Where(r =>
                r.Source == source
                && r.FinishedAt == null
                && r.Status == SyncRunStatus.Running
                && r.UpdatedAt < cutoff
            )
            .ExecuteUpdateAsync(
                s =>
                    s.SetProperty(r => r.Status, SyncRunStatus.Failed)
                        .SetProperty(r => r.FinishedAt, now)
                        .SetProperty(r => r.Error, StaleRunError)
                        .SetProperty(r => r.UpdatedAt, now),
                ct
            );
        if (reaped > 0)
        {
            await NotifyAsync(db, ct);
            LogReaped(logger, SyncSourcesCatalog.ToWireValue(source), reaped);
        }
    }

    private async Task<Guid?> CreateOrClaimRunAsync(
        SyncSource source,
        Guid? runId,
        Guid? byUserId,
        CancellationToken ct
    )
    {
        var now = clock.GetUtcNow();
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();

        Guid targetId;
        if (runId is null)
        {
            targetId = Guid.CreateVersion7();
            db.SyncRuns.Add(
                new SyncRunEntity
                {
                    Id = targetId,
                    Source = source,
                    Status = SyncRunStatus.Running,
                    ByUserId = byUserId,
                    Trigger = byUserId.HasValue ? SyncTrigger.Manual : SyncTrigger.Cli,
                    StartedAt = now,
                    CreatedAt = now,
                    UpdatedAt = now,
                }
            );

            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException ex)
                when (ex.InnerException
                        is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }
                )
            {
                LogAlreadyRunning(logger, SyncSourcesCatalog.ToWireValue(source));
                return null;
            }
        }
        else
        {
            targetId = runId.Value;
            var updated = await db
                .SyncRuns.Where(r => r.Id == targetId && r.Source == source && r.FinishedAt == null)
                .ExecuteUpdateAsync(
                    s =>
                        s.SetProperty(r => r.Status, SyncRunStatus.Running)
                            .SetProperty(r => r.StartedAt, r => r.StartedAt ?? now)
                            .SetProperty(r => r.UpdatedAt, now),
                    ct
                );
            if (updated == 0)
            {
                return null;
            }
        }

        await NotifyAsync(db, ct);
        return targetId;
    }

    private async Task CompleteAsync(
        Guid runId,
        SyncSource source,
        string? result,
        string? error,
        bool pendingOnly,
        CancellationToken ct
    )
    {
        var now = clock.GetUtcNow();
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        var status = error is null ? SyncRunStatus.Finished : SyncRunStatus.Failed;
        var changed = await db
            .SyncRuns.Where(r =>
                r.Id == runId
                && r.Source == source
                && r.FinishedAt == null
                && (!pendingOnly || r.Status == SyncRunStatus.Pending)
            )
            .ExecuteUpdateAsync(
                s =>
                    s.SetProperty(r => r.Status, status)
                        .SetProperty(r => r.Result, result)
                        .SetProperty(r => r.Error, error)
                        .SetProperty(r => r.FinishedAt, now)
                        .SetProperty(r => r.UpdatedAt, now),
                ct
            );
        if (changed == 0)
        {
            return;
        }
        await NotifyAsync(db, ct);
        if (error is null)
        {
            LogFinished(logger, runId, SyncSourcesCatalog.ToWireValue(source));
        }
        else
        {
            LogFailed(logger, runId, SyncSourcesCatalog.ToWireValue(source));
        }
    }

    private async Task NotifyAsync(FanFanDbContext db, CancellationToken ct)
    {
        try
        {
            await db.Database.ExecuteSqlAsync(
                $"SELECT pg_notify('fanfan_live', {NotifySignal})",
                ct
            );
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            // Status is committed. A missed refresh must not change its outcome.
            LogSignalFailed(logger, ex);
        }
    }

    private async Task<IAsyncDisposable?> TryAcquireLockAsync(
        SyncSource source,
        CancellationToken ct
    )
    {
        // Use the same numeric key as workers running the SQL implementation during a rollout.
        await using var command = dataSource.CreateCommand("SELECT hashtextextended(@key, 0)");
        command.Parameters.AddWithValue("key", $"sync:{SyncSourcesCatalog.ToWireValue(source)}");
        var key = (long)(await command.ExecuteScalarAsync(ct))!;
        var syncLock = new PostgresDistributedLock(new PostgresAdvisoryLockKey(key), dataSource);
        return await syncLock.TryAcquireAsync(TimeSpan.Zero, ct);
    }

    public sealed class ActiveSyncRun(
        SyncRunTracker tracker,
        IAsyncDisposable lockHandle,
        Guid runId,
        SyncSource source
    ) : IAsyncDisposable
    {
        private bool _completed;

        public Guid Id => runId;

        public async Task FinishAsync(string result, CancellationToken ct)
        {
            await tracker.CompleteAsync(runId, source, result, null, false, ct);
            _completed = true;
            await lockHandle.DisposeAsync();
        }

        public async Task FailAsync(string error, CancellationToken ct)
        {
            await tracker.CompleteAsync(runId, source, null, error, false, ct);
            _completed = true;
            await lockHandle.DisposeAsync();
        }

        public async ValueTask DisposeAsync()
        {
            if (!_completed)
            {
                await lockHandle.DisposeAsync();
            }
        }
    }
}
