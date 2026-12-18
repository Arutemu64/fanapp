using FanFan.Api.Data;
using FanFan.Api.Features.Sync;

namespace FanFan.Api.Cli;

public static partial class OperatorCli
{
    private static async Task<int> RunSyncTcloudAsync(
        IServiceProvider services,
        TextWriter stdout,
        CancellationToken cancellationToken
    )
    {
        await using var scope = services.CreateAsyncScope();
        var sync = scope.ServiceProvider.GetRequiredService<SyncExecutor>();
        var ok = await sync.ExecuteTicketsSyncAsync(
            runId: null,
            UserEntity.SystemUserId,
            cancellationToken
        );
        if (!ok)
        {
            return 1;
        }

        stdout.WriteLine("TicketsCloud sync finished");
        return 0;
    }

    private static async Task<int> RunSyncCosplay2Async(
        IServiceProvider services,
        TextWriter stdout,
        CancellationToken cancellationToken
    )
    {
        await using var scope = services.CreateAsyncScope();
        var sync = scope.ServiceProvider.GetRequiredService<SyncExecutor>();
        var ok = await sync.ExecuteCosplaySyncAsync(
            runId: null,
            UserEntity.SystemUserId,
            cancellationToken
        );
        if (!ok)
        {
            return 1;
        }

        stdout.WriteLine("Cosplay2 sync finished");
        return 0;
    }
}
