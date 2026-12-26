using System.Text.Json;
using FanFan.Api.Configuration;
using FanFan.Api.Features.Schedule;
using FanFan.Api.Features.Settings;
using Microsoft.Extensions.Options;
using Npgsql;

namespace FanFan.Api.Features.Realtime;

internal sealed partial class LiveEvents(
    IOptions<DatabaseOptions> database,
    LiveEventStreams streams,
    NotificationBatchDispatcher batches,
    ScheduleCache scheduleCache,
    PublicConfigCache publicConfig,
    ILogger<LiveEvents> logger
) : BackgroundService
{
    [LoggerMessage(1, LogLevel.Warning, "Realtime listener disconnected. Retrying in one second")]
    private static partial void Disconnected(ILogger logger, Exception exception);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var dispatcher = batches.RunAsync(stoppingToken);
        var connectionString = new NpgsqlConnectionStringBuilder(
            database.Value.BuildConnectionString()
        )
        {
            KeepAlive = 15,
            Pooling = false,
        };
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    await using var connection = new NpgsqlConnection(
                        connectionString.ConnectionString
                    );
                    connection.Notification += (_, signal) => Invalidate(signal.Payload);
                    await connection.OpenAsync(stoppingToken);
                    await using var command = new NpgsqlCommand("LISTEN fanfan_live", connection);
                    await command.ExecuteNonQueryAsync(stoppingToken);
                    // Discard any snapshot built during a gap in LISTEN coverage.
                    scheduleCache.Invalidate();
                    publicConfig.Invalidate();
                    streams.Listening();

                    while (!stoppingToken.IsCancellationRequested)
                    {
                        await connection.WaitAsync(stoppingToken);
                    }
                }
                catch (NpgsqlException error) when (!stoppingToken.IsCancellationRequested)
                {
                    Disconnected(logger, error);
                }
                finally
                {
                    // A LISTEN gap can lose signals. Reconnecting triggers the SPA's catch-up.
                    scheduleCache.Invalidate();
                    publicConfig.Invalidate();
                    streams.Disconnected();
                }

                await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
            }
        }
        finally
        {
            batches.Complete();
            await dispatcher;
        }
    }

    private void Invalidate(string payload)
    {
        try
        {
            using var json = JsonDocument.Parse(payload);
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            if (
                root.TryGetProperty("event", out var name)
                && name.ValueKind == JsonValueKind.String
            )
            {
                if (name.ValueEquals(SseEventName.ScheduleUpdated.ToWireValue()))
                {
                    scheduleCache.Invalidate();
                    streams.PublishSignal(SseEventName.ScheduleUpdated);
                    return;
                }

                if (name.ValueEquals(SseEventName.ConfigUpdated.ToWireValue()))
                {
                    publicConfig.Invalidate();
                    streams.PublishSignal(SseEventName.ConfigUpdated);
                    return;
                }

                if (name.ValueEquals(SseEventName.NotificationsUpdated.ToWireValue()))
                {
                    streams.PublishSignal(SseEventName.NotificationsUpdated);
                    return;
                }

                if (name.ValueEquals(SseEventName.SyncRunUpdated.ToWireValue()))
                {
                    streams.PublishSignal(SseEventName.SyncRunUpdated);
                    return;
                }
            }

            // Neither the recipient nor the body is trusted to NOTIFY; re-read by batch_id from PostgreSQL.
            if (
                root.TryGetProperty("batch_id", out var rawBatchId)
                && rawBatchId.ValueKind == JsonValueKind.String
                && Guid.TryParse(rawBatchId.GetString(), out var batchId)
            )
            {
                batches.Enqueue(batchId);
            }
        }
        catch (JsonException)
        {
            // Other database sessions can send arbitrary NOTIFY payloads.
        }
    }
}
