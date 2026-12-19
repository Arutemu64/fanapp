using FanFan.Api.Common;
using FanFan.Api.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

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

    public async Task ReapStaleAsync(SyncSource source, CancellationToken ct)
    {
        await using var lockHandle = await TryAcquireLockAsync(source, ct);
        if (lockHandle is null)
        {
            return;
        }

        await ReapStaleHoldingLockAsync(source, ct);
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
            await ReapStaleHoldingLockAsync(source, ct);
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
            .SyncRuns.Where(r => r.Source == source && r.FinishedAt == null && r.CreatedAt < cutoff)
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
                .SyncRuns.Where(r =>
                    r.Id == targetId
                    && r.Status != SyncRunStatus.Finished
                    && r.Status != SyncRunStatus.Failed
                )
                .ExecuteUpdateAsync(
                    s =>
                        s.SetProperty(r => r.Status, SyncRunStatus.Running)
                            .SetProperty(r => r.StartedAt, now)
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

    private async Task FinishRunAsync(
        Guid runId,
        SyncSource source,
        string result,
        CancellationToken ct
    )
    {
        var now = clock.GetUtcNow();
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        await db
            .SyncRuns.Where(r => r.Id == runId)
            .ExecuteUpdateAsync(
                s =>
                    s.SetProperty(r => r.Status, SyncRunStatus.Finished)
                        .SetProperty(r => r.Result, result)
                        .SetProperty(r => r.FinishedAt, now)
                        .SetProperty(r => r.UpdatedAt, now),
                ct
            );
        await NotifyAsync(db, ct);
        LogFinished(logger, runId, SyncSourcesCatalog.ToWireValue(source));
    }

    private async Task FailRunAsync(
        Guid runId,
        SyncSource source,
        string error,
        CancellationToken ct
    )
    {
        var now = clock.GetUtcNow();
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        await db
            .SyncRuns.Where(r => r.Id == runId)
            .ExecuteUpdateAsync(
                s =>
                    s.SetProperty(r => r.Status, SyncRunStatus.Failed)
                        .SetProperty(r => r.Error, error)
                        .SetProperty(r => r.FinishedAt, now)
                        .SetProperty(r => r.UpdatedAt, now),
                ct
            );
        await NotifyAsync(db, ct);
        LogFailed(logger, runId, SyncSourcesCatalog.ToWireValue(source));
    }

    private static Task<int> NotifyAsync(FanFanDbContext db, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync($"SELECT pg_notify('fanfan_live', {NotifySignal})", ct);

    private async Task<AdvisoryLockHandle?> TryAcquireLockAsync(
        SyncSource source,
        CancellationToken ct
    )
    {
        var key = $"sync:{SyncSourcesCatalog.ToWireValue(source)}";
        var connection = await dataSource.OpenConnectionAsync(ct);
        try
        {
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT pg_try_advisory_lock(hashtextextended(@key, 0))";
            cmd.Parameters.AddWithValue("key", key);
            var acquired = (bool)(await cmd.ExecuteScalarAsync(ct) ?? false);
            if (!acquired)
            {
                await connection.DisposeAsync();
                return null;
            }

            return new AdvisoryLockHandle(connection, key);
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    public sealed class ActiveSyncRun(
        SyncRunTracker tracker,
        AdvisoryLockHandle lockHandle,
        Guid runId,
        SyncSource source
    ) : IAsyncDisposable
    {
        private bool _completed;

        public Guid Id => runId;

        public async Task FinishAsync(string result, CancellationToken ct)
        {
            await tracker.FinishRunAsync(runId, source, result, ct);
            _completed = true;
            await lockHandle.DisposeAsync();
        }

        public async Task FailAsync(string error, CancellationToken ct)
        {
            await tracker.FailRunAsync(runId, source, error, ct);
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

    public sealed class AdvisoryLockHandle(NpgsqlConnection connection, string key)
        : IAsyncDisposable
    {
        private int _disposed;

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            try
            {
                await using var cmd = connection.CreateCommand();
                cmd.CommandText = "SELECT pg_advisory_unlock(hashtextextended(@key, 0))";
                cmd.Parameters.AddWithValue("key", key);
                await cmd.ExecuteNonQueryAsync();
            }
            catch (NpgsqlException)
            {
                // Closing the connection drops session-level advisory locks automatically.
            }
            finally
            {
                await connection.DisposeAsync();
            }
        }
    }
}
