using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading.Channels;
using FanFan.Api.Common;
using FanFan.Api.Common.Identity;
using FanFan.Api.Configuration;
using FanFan.Api.Data;
using FanFan.Api.Features.Notifications;
using FanFan.Api.Features.Schedule;
using FanFan.Api.Features.Settings;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace FanFan.Api.Features.Realtime;

public sealed partial class LiveEvents(
    IOptions<DatabaseOptions> database,
    IServiceScopeFactory scopes,
    ScheduleCache scheduleCache,
    PublicConfigCache publicConfig,
    ILogger<LiveEvents> logger
) : BackgroundService
{
    private readonly Lock _gate = new();
    private readonly Dictionary<Channel<SseItem<string>>, Guid?> _clients = [];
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
                    // Discard any snapshot built during a gap in LISTEN coverage.
                    scheduleCache.Invalidate();
                    publicConfig.Invalidate();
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
                    scheduleCache.Invalidate();
                    publicConfig.Invalidate();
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
                        Publish(row.UserId, new SseItem<string>(json, "notification_created"));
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
                && name.GetString()
                    is ("config_updated" or "schedule_updated" or "sync_run_updated")
                        and var eventName
            )
            {
                if (eventName == "schedule_updated")
                {
                    scheduleCache.Invalidate();
                }
                else if (eventName == "config_updated")
                {
                    publicConfig.Invalidate();
                }

                Publish(null, new SseItem<string>("{}", eventName));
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
            new SseItem<string>(JsonSerializer.Serialize(notification), "notification_created")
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

    private void Publish(Guid? recipient, SseItem<string> item)
    {
        lock (_gate)
        {
            foreach (var (client, userId) in _clients)
            {
                if ((recipient is null || userId == recipient) && !client.Writer.TryWrite(item))
                {
                    client.Writer.TryComplete();
                }
            }
        }
    }

    private async Task<bool> TrySubscribeAsync(
        Channel<SseItem<string>> client,
        Guid? userId,
        CancellationToken ct
    )
    {
        try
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
                        return true;
                    }
                }

                await listening.WaitAsync(ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return false;
        }
    }

    public ServerSentEventsResult<string> Stream(
        HttpContext context,
        IHostApplicationLifetime lifetime
    )
    {
        context.Response.Headers["X-Accel-Buffering"] = "no";
        var session =
            context.User.Identity?.IsAuthenticated == true
                ? context.RequestServices.GetRequiredService<CurrentUserProvider>().Session
                : null;
        return TypedResults.ServerSentEvents(
            ReadEventsAsync(session, lifetime.ApplicationStopping, context.RequestAborted)
        );
    }

    private async Task<bool> IsActiveAsync(string tokenHash, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        var now = scope.ServiceProvider.GetRequiredService<TimeProvider>().GetUtcNow();
        var oldest = now - AuthSessionEntity.AbsoluteLifetime;
        return await db.AuthSessions.AnyAsync(
            s => s.TokenHash == tokenHash && s.ExpiresAt > now && s.CreatedAt > oldest,
            ct
        );
    }

    private async IAsyncEnumerable<SseItem<string>> ReadEventsAsync(
        AuthSessionEntity? session,
        CancellationToken applicationStopping,
        [EnumeratorCancellation] CancellationToken requestAborted
    )
    {
        var userId = session?.UserId;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(
            requestAborted,
            applicationStopping
        );
        var ct = stop.Token;
        var client = Channel.CreateBounded<SseItem<string>>(64);
        try
        {
            if (!await TrySubscribeAsync(client, userId, ct))
            {
                yield break;
            }

            var handshake = JsonSerializer.Serialize(
                new
                {
                    serverTime = DateTimeOffset.UtcNow,
                    authenticated = userId.HasValue,
                    connectionId = Guid.NewGuid(),
                },
                FanFanJson.DefaultOptions
            );
            yield return new SseItem<string>(handshake, "connection_established");

            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
            var ping = timer.WaitForNextTickAsync(ct).AsTask();
            var available = client.Reader.WaitToReadAsync(ct).AsTask();
            while (!ct.IsCancellationRequested)
            {
                var (hasNext, item, nextPing, nextAvailable) = await WaitNextItemAsync(
                    client.Reader,
                    timer,
                    ping,
                    available,
                    ct
                );
                // Recheck on heartbeats and before sending private data, including across replicas.
                if (
                    !hasNext
                    || (
                        session is not null
                        && item.EventType is "ping" or "notification_created"
                        && !await IsActiveAsync(session.TokenHash, ct)
                    )
                )
                {
                    break;
                }

                ping = nextPing;
                available = nextAvailable;
                yield return item;
            }
        }
        finally
        {
            lock (_gate)
            {
                _clients.Remove(client);
            }
        }
    }

    private static async Task<(
        bool HasNext,
        SseItem<string> Item,
        Task<bool> NextPing,
        Task<bool> NextAvailable
    )> WaitNextItemAsync(
        ChannelReader<SseItem<string>> reader,
        PeriodicTimer timer,
        Task<bool> ping,
        Task<bool> available,
        CancellationToken ct
    )
    {
        try
        {
            if (await Task.WhenAny(ping, available) == ping)
            {
                if (!await ping)
                {
                    return (false, default, ping, available);
                }

                return (
                    true,
                    new SseItem<string>("{}", "ping"),
                    timer.WaitForNextTickAsync(ct).AsTask(),
                    available
                );
            }

            if (await available && reader.TryRead(out var item))
            {
                return (true, item, ping, reader.WaitToReadAsync(ct).AsTask());
            }

            return (false, default, ping, available);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return (false, default, ping, available);
        }
    }
}
