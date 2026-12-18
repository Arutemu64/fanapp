using FanFan.Api.Data;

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
