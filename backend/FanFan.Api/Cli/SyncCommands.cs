using FanFan.Api.Data;
using FanFan.Api.Features.Sync;

namespace FanFan.Api.Cli;

public static partial class OperatorCli
{
    private static async Task<int> RunSyncAsync(
        IServiceProvider services,
        SyncSource source,
        TextWriter stdout,
        CancellationToken cancellationToken
    )
    {
        await using var scope = services.CreateAsyncScope();
        var sync = scope.ServiceProvider.GetRequiredService<SyncExecutor>();
        var outcome = await sync.ExecuteAsync(
            source,
            runId: null,
            actorId: null,
            cancellationToken
        );
        var name = source == SyncSource.Tcloud ? "TicketsCloud" : "Cosplay2";
        if (outcome == SyncOutcome.Skipped)
        {
            stdout.WriteLine($"{name} sync skipped (already active)");
            return 1;
        }
        if (outcome == SyncOutcome.Failed)
        {
            return 1;
        }
        stdout.WriteLine($"{name} sync finished");
        return 0;
    }
}
