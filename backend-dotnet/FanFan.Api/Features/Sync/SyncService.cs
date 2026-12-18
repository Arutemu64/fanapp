using FanFan.Api.Common;
using FanFan.Api.Configuration;
using FanFan.Api.Data;
using FanFan.Api.Features.Auth;
using FanFan.Api.Features.Tickets;
using FanFan.Api.Features.Voting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using Wolverine.EntityFrameworkCore;

namespace FanFan.Api.Features.Sync;

public sealed record RunSyncCommand(Guid SyncRunId, SyncSource Source);

public sealed record ScheduledTcloudSync;

public sealed record ScheduledCosplay2Sync;

public static class RunSyncCommandHandler
{
    public static async Task Handle(
        RunSyncCommand command,
        IServiceScopeFactory scopes,
        CancellationToken ct
    )
    {
        // Resolve SyncExecutor per execution so AddHttpClient typed clients work with Wolverine codegen.
        await using var scope = scopes.CreateAsyncScope();
        var executor = scope.ServiceProvider.GetRequiredService<SyncExecutor>();
        switch (command.Source)
        {
            case SyncSource.Tcloud:
                await executor.ExecuteTicketsSyncAsync(command.SyncRunId, actorId: null, ct);
                break;
            case SyncSource.Cosplay2:
                await executor.ExecuteCosplaySyncAsync(command.SyncRunId, actorId: null, ct);
                break;
            default:
                throw new ArgumentOutOfRangeException(
                    nameof(command),
                    command.Source,
                    "Unknown sync source."
                );
        }
    }

    public static async Task Handle(
        ScheduledTcloudSync message,
        IServiceScopeFactory scopes,
        CancellationToken ct
    )
    {
        await using var scope = scopes.CreateAsyncScope();
        var executor = scope.ServiceProvider.GetRequiredService<SyncExecutor>();
        await executor.ExecuteTicketsSyncAsync(runId: null, UserEntity.SystemUserId, ct);
    }

    public static async Task Handle(
        ScheduledCosplay2Sync message,
        IServiceScopeFactory scopes,
        CancellationToken ct
    )
    {
        await using var scope = scopes.CreateAsyncScope();
        var executor = scope.ServiceProvider.GetRequiredService<SyncExecutor>();
        await executor.ExecuteCosplaySyncAsync(runId: null, UserEntity.SystemUserId, ct);
    }
}

public sealed partial class SyncRunTracker(
    NpgsqlDataSource dataSource,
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

        await using var conn = await dataSource.OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE "SyncRuns"
            SET "Status" = @status, "FinishedAt" = @now, "Error" = @error, "UpdatedAt" = @now
            WHERE "Source" = @source AND "FinishedAt" IS NULL AND "CreatedAt" < @cutoff
            """;
        cmd.Parameters.AddWithValue("status", nameof(SyncRunStatus.Failed));
        cmd.Parameters.AddWithValue("now", now);
        cmd.Parameters.AddWithValue("error", StaleRunError);
        cmd.Parameters.AddWithValue("source", source.ToString());
        cmd.Parameters.AddWithValue("cutoff", cutoff);

        var reaped = await cmd.ExecuteNonQueryAsync(ct);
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
        await using var conn = await dataSource.OpenConnectionAsync(ct);

        Guid targetId;
        if (runId is null)
        {
            targetId = Guid.CreateVersion7();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO "SyncRuns" ("Id", "Source", "Status", "ByUserId", "StartedAt", "CreatedAt", "UpdatedAt")
                VALUES (@id, @source, @status, @byUserId, @now, @now, @now)
                """;
            cmd.Parameters.AddWithValue("id", targetId);
            cmd.Parameters.AddWithValue("source", source.ToString());
            cmd.Parameters.AddWithValue("status", nameof(SyncRunStatus.Running));
            cmd.Parameters.AddWithValue("byUserId", (object?)byUserId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("now", now);

            try
            {
                await cmd.ExecuteNonQueryAsync(ct);
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
            {
                LogAlreadyRunning(logger, SyncSourcesCatalog.ToWireValue(source));
                return null;
            }
        }
        else
        {
            targetId = runId.Value;
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                UPDATE "SyncRuns"
                SET "Status" = @status, "StartedAt" = @now, "UpdatedAt" = @now
                WHERE "Id" = @id AND "Status" NOT IN ('Finished', 'Failed')
                """;
            cmd.Parameters.AddWithValue("id", targetId);
            cmd.Parameters.AddWithValue("status", nameof(SyncRunStatus.Running));
            cmd.Parameters.AddWithValue("now", now);

            var updated = await cmd.ExecuteNonQueryAsync(ct);
            if (updated == 0)
            {
                return null;
            }
        }

        await NotifyAsync(conn, ct);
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
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE "SyncRuns"
            SET "Status" = @status, "Result" = @result, "FinishedAt" = @now, "UpdatedAt" = @now
            WHERE "Id" = @id
            """;
        cmd.Parameters.AddWithValue("id", runId);
        cmd.Parameters.AddWithValue("status", nameof(SyncRunStatus.Finished));
        cmd.Parameters.AddWithValue("result", result);
        cmd.Parameters.AddWithValue("now", now);
        await cmd.ExecuteNonQueryAsync(ct);
        await NotifyAsync(conn, ct);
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
        await using var conn = await dataSource.OpenConnectionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            UPDATE "SyncRuns"
            SET "Status" = @status, "Error" = @error, "FinishedAt" = @now, "UpdatedAt" = @now
            WHERE "Id" = @id
            """;
        cmd.Parameters.AddWithValue("id", runId);
        cmd.Parameters.AddWithValue("status", nameof(SyncRunStatus.Failed));
        cmd.Parameters.AddWithValue("error", error);
        cmd.Parameters.AddWithValue("now", now);
        await cmd.ExecuteNonQueryAsync(ct);
        await NotifyAsync(conn, ct);
        LogFailed(logger, runId, SyncSourcesCatalog.ToWireValue(source));
    }

    private static async Task NotifyAsync(NpgsqlConnection conn, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT pg_notify('fanfan_live', @signal)";
        cmd.Parameters.AddWithValue("signal", NotifySignal);
        await cmd.ExecuteNonQueryAsync(ct);
    }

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

    public async Task<ListSyncSourcesOutput> ListSourcesAsync(CancellationToken ct)
    {
        var latestBySource = new Dictionary<SyncSource, SyncRunDto>();
        foreach (var source in SyncSourcesCatalog.All)
        {
            var latest = await db
                .SyncRuns.AsNoTracking()
                .Where(r => r.Source == source)
                .OrderByDescending(r => r.CreatedAt)
                .ThenByDescending(r => r.Id)
                .Select(r => new SyncRunDto(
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
            .All.Select(source => new SyncSourceStatusDto(
                source,
                IsSourceAvailable(source),
                latestBySource.GetValueOrDefault(source)
            ))
            .ToList();
        return new ListSyncSourcesOutput(items);
    }

    public async Task<SyncRunDto> RequestSyncAsync(SyncSource source, CancellationToken ct)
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
        return new SyncRunDto(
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
