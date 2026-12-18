using System.Security.Claims;
using System.Text.Json;
using System.Threading.Channels;
using FanFan.Api.Common;
using FanFan.Api.Configuration;
using FanFan.Api.Data;
using FanFan.Api.Features.Notifications;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace FanFan.Api.Features.Realtime;

public sealed partial class LiveEvents(
    IOptions<DatabaseOptions> database,
    IServiceScopeFactory scopes,
    ILogger<LiveEvents> logger
) : BackgroundService
{
    private readonly Lock _gate = new();
    private readonly Dictionary<Channel<string>, Guid?> _clients = [];
    private readonly Channel<Guid> _batchSignals = Channel.CreateBounded<Guid>(256);
    private TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);

    [LoggerMessage(1, LogLevel.Warning, "Realtime listener disconnected. Retrying in one second")]
    private static partial void Disconnected(ILogger logger, Exception exception);

    [LoggerMessage(2, LogLevel.Warning, "Failed to dispatch realtime notification batch {BatchId}")]
    private static partial void BatchDispatchFailed(
        ILogger logger,
        Guid batchId,
        Exception exception
    );

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var dispatcher = DispatchBatchesAsync(stoppingToken);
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
                    lock (_gate)
                    {
                        _ready.TrySetResult();
                    }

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
                    lock (_gate)
                    {
                        CloseAllClientsLocked();

                        if (_ready.Task.IsCompleted)
                        {
                            _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
                        }
                    }
                }

                await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
            }
        }
        finally
        {
            _batchSignals.Writer.TryComplete();
            await dispatcher;
        }
    }

    private async Task DispatchBatchesAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var batchId in _batchSignals.Reader.ReadAllAsync(stoppingToken))
            {
                bool hasClients;
                lock (_gate)
                {
                    hasClients = _clients.Count > 0;
                }

                if (!hasClients)
                {
                    continue;
                }

                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
                    var rows = await db
                        .Notifications.AsNoTracking()
                        .Where(n =>
                            db.NotificationDeliveries.Any(d =>
                                d.BatchId == batchId && d.NotificationId == n.Id
                            )
                        )
                        .ToListAsync(stoppingToken);

                    foreach (var row in rows)
                    {
                        var dto = new NotificationDto(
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
                        Publish(row.UserId, $"event: notification_created\ndata: {json}\n\n");
                    }
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    BatchDispatchFailed(logger, batchId, ex);
                    // Close open streams so clients reconnect and fetch missed notifications.
                    CloseAllClients();
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Host shutdown.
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
                && name.GetString() is "config_updated" or "schedule_updated" or "sync_run_updated"
            )
            {
                Publish(null, $"event: {name.GetString()}\ndata: {{}}\n\n");
                return;
            }

            // Neither the recipient nor the body is trusted to NOTIFY; re-read by batch_id from PostgreSQL.
            if (
                root.TryGetProperty("batch_id", out var rawBatchId)
                && rawBatchId.ValueKind == JsonValueKind.String
                && Guid.TryParse(rawBatchId.GetString(), out var batchId)
            )
            {
                if (!_batchSignals.Writer.TryWrite(batchId))
                {
                    CloseAllClients();
                }
            }
        }
        catch (JsonException)
        {
            // Other database sessions can send arbitrary NOTIFY payloads.
        }
    }

    // Only trusted application code can supply a notification and its recipient.
    public void NotifyUser(Guid recipient, JsonElement notification) =>
        Publish(
            recipient,
            $"event: notification_created\ndata: {JsonSerializer.Serialize(notification)}\n\n"
        );

    private void CloseAllClients()
    {
        lock (_gate)
        {
            CloseAllClientsLocked();
        }
    }

    private void CloseAllClientsLocked()
    {
        foreach (var client in _clients.Keys)
        {
            client.Writer.TryComplete();
        }
    }

    private void Publish(Guid? recipient, string frame)
    {
        lock (_gate)
        {
            foreach (var (client, userId) in _clients)
            {
                if ((recipient is null || userId == recipient) && !client.Writer.TryWrite(frame))
                {
                    client.Writer.TryComplete();
                }
            }
        }
    }

    private async Task SubscribeAsync(Channel<string> client, Guid? userId, CancellationToken ct)
    {
        while (true)
        {
            Task listening;
            lock (_gate)
            {
                listening = _ready.Task;
                if (listening.IsCompletedSuccessfully)
                {
                    _clients.Add(client, userId);
                    return;
                }
            }

            await listening.WaitAsync(ct);
        }
    }

    public async Task StreamAsync(HttpContext context, IHostApplicationLifetime lifetime)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(
            context.RequestAborted,
            lifetime.ApplicationStopping
        );
        var ct = stop.Token;
        Guid? userId = Guid.TryParse(
            context.User.FindFirstValue(ClaimTypes.NameIdentifier),
            out var id
        )
            ? id
            : null;
        var client = Channel.CreateBounded<string>(64);
        try
        {
            await SubscribeAsync(client, userId, ct);
            context.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();
            var response = context.Response;
            response.ContentType = "text/event-stream";
            response.Headers["X-Accel-Buffering"] = "no";
            var handshake = JsonSerializer.Serialize(
                new
                {
                    server_time = DateTimeOffset.UtcNow,
                    authenticated = userId.HasValue,
                    connection_id = Guid.NewGuid(),
                }
            );
            await response.WriteAsync($"event: connection_established\ndata: {handshake}\n\n", ct);

            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
            var ping = timer.WaitForNextTickAsync(ct).AsTask();
            var available = client.Reader.WaitToReadAsync(ct).AsTask();
            while (!ct.IsCancellationRequested)
            {
                await response.Body.FlushAsync(ct);
                if (await Task.WhenAny(ping, available) == ping)
                {
                    await ping;
                    await response.WriteAsync("event: ping\ndata: {}\n\n", ct);
                    ping = timer.WaitForNextTickAsync(ct).AsTask();
                }
                else if (await available && client.Reader.TryRead(out var frame))
                {
                    await response.WriteAsync(frame, ct);
                    available = client.Reader.WaitToReadAsync(ct).AsTask();
                }
                else
                {
                    break;
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Client disconnect or host shutdown.
        }
        finally
        {
            lock (_gate)
            {
                _clients.Remove(client);
            }
        }
    }
}
