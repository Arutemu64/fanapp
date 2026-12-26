using FanFan.Api.Data;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FanFan.Tests;

internal static class PostgresLocks
{
    internal static async Task WaitForBlockAsync(
        FanFanDbContext db,
        Task<HttpResponseMessage> requestTask,
        CancellationToken ct
    )
    {
        while (!requestTask.IsCompleted)
        {
            var blocked = await db
                .Database.SqlQueryRaw<bool>(
                    """
                    SELECT EXISTS (
                        SELECT 1
                        FROM pg_locks holder
                        JOIN pg_locks waiter
                            ON waiter.locktype = 'transactionid'
                            AND waiter.transactionid = holder.transactionid
                            AND NOT waiter.granted
                        WHERE holder.pid = pg_backend_pid()
                            AND holder.locktype = 'transactionid'
                            AND holder.granted
                    ) AS "Value"
                    """
                )
                .SingleAsync(ct);
            if (blocked)
            {
                return;
            }
            await Task.Delay(25, ct);
        }
        using var earlyResponse = await requestTask;
        Assert.Fail($"Expected a blocked request, received {earlyResponse.StatusCode}.");
    }
}
