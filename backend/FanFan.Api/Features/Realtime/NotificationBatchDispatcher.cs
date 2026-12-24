using System.Text.Json;
using System.Threading.Channels;
using FanFan.Api.Common;
using FanFan.Api.Data;
using FanFan.Api.Features.Notifications;
using Microsoft.EntityFrameworkCore;

namespace FanFan.Api.Features.Realtime;

internal sealed partial class NotificationBatchDispatcher(
    IServiceScopeFactory scopes,
    LiveEventStreams streams,
    ILogger<LiveEvents> logger
)
{
    private sealed record Batch(long Generation, Guid Id);

    private readonly Channel<Batch> _queue = Channel.CreateBounded<Batch>(256);

    [LoggerMessage(2, LogLevel.Warning, "Failed to dispatch realtime notification batch {BatchId}")]
    private static partial void BatchDispatchFailed(
        ILogger logger,
        Guid batchId,
        Exception exception
    );

    internal void Enqueue(Guid batchId)
    {
        var generation = streams.Generation;
        if (!_queue.Writer.TryWrite(new Batch(generation, batchId)))
        {
            streams.CloseAllClients(generation);
        }
    }

    internal void Complete() => _queue.Writer.TryComplete();

    internal async Task RunAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var (generation, batchId) in _queue.Reader.ReadAllAsync(stoppingToken))
            {
                if (!streams.HasClients(generation))
                {
                    continue;
                }

                try
                {
                    await DispatchAsync(generation, batchId, stoppingToken);
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    BatchDispatchFailed(logger, batchId, ex);
                    // Close open streams so clients reconnect and fetch missed notifications.
                    streams.CloseAllClients(generation);
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Host shutdown.
        }
    }

    private async Task DispatchAsync(long generation, Guid batchId, CancellationToken stoppingToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        var rows = await db
            .Notifications.AsNoTracking()
            .Where(n =>
                db.NotificationDeliveries.Any(d => d.BatchId == batchId && d.NotificationId == n.Id)
            )
            .ToListAsync(stoppingToken);

        foreach (var row in rows)
        {
            var dto = new NotificationResponse(
                row.Id,
                row.Title,
                row.Body,
                row.Type,
                row.Path,
                row.MailingId,
                row.CreatedAt,
                row.SeenAt
            );
            var json = JsonSerializer.Serialize(dto, FanFanJson.DefaultOptions);
            streams.PublishNotification(row.UserId, json, generation);
        }
    }
}
