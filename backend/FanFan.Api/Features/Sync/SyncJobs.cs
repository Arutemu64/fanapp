using FanFan.Api.Data;
using Wolverine;
using Wolverine.Attributes;

namespace FanFan.Api.Features.Sync;

public sealed record RunSyncCommand(Guid SyncRunId, SyncSource Source);

public sealed record ScheduledTcloudSync;

public sealed record ScheduledCosplay2Sync;

public sealed record RecoverSyncRuns;

public static class RunSyncCommandHandler
{
    private const int ImportTimeoutSeconds = 30 * 60;

    // A paginated import can outlive the default one-minute handler timeout.
    [MessageTimeout(ImportTimeoutSeconds)]
    public static async Task Handle(
        RunSyncCommand command,
        IServiceScopeFactory scopes,
        CancellationToken ct
    )
    {
        await using var scope = scopes.CreateAsyncScope();
        var executor = scope.ServiceProvider.GetRequiredService<SyncExecutor>();
        await executor.ExecuteAsync(command.Source, command.SyncRunId, actorId: null, ct);
    }

    public static Task Handle(
        ScheduledTcloudSync message,
        Envelope envelope,
        IServiceScopeFactory scopes,
        CancellationToken ct
    ) => ScheduleAsync(SyncSource.Tcloud, envelope.Id, scopes, ct);

    public static Task Handle(
        ScheduledCosplay2Sync message,
        Envelope envelope,
        IServiceScopeFactory scopes,
        CancellationToken ct
    ) => ScheduleAsync(SyncSource.Cosplay2, envelope.Id, scopes, ct);

    private static async Task ScheduleAsync(
        SyncSource source,
        Guid occurrenceId,
        IServiceScopeFactory scopes,
        CancellationToken ct
    )
    {
        // Keep the admission outbox independent of the incoming schedule envelope.
        await using var scope = scopes.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<SyncService>();
        await service.ScheduleAsync(source, occurrenceId, ct);
    }

    public static async Task Handle(
        RecoverSyncRuns message,
        SyncRunTracker tracker,
        CancellationToken ct
    )
    {
        foreach (var source in SyncSourcesCatalog.All)
        {
            await tracker.ReapStaleAsync(source, ct);
        }
    }
}
