using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading.Channels;
using FanFan.Api.Common;
using FanFan.Api.Common.Identity;
using FanFan.Api.Data;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace FanFan.Api.Features.Realtime;

internal sealed class LiveEventStreams(IServiceScopeFactory scopes)
{
    internal const int ClientCapacity = 64;
    private readonly Lock _gate = new();
    private readonly HashSet<Client> _clients = [];
    private long _generation;
    private TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private sealed class Client(Guid? userId)
    {
        internal Guid? UserId { get; } = userId;
        internal Channel<SseItem<string>> Events { get; } =
            Channel.CreateBounded<SseItem<string>>(ClientCapacity);
        internal volatile bool Closed;

        internal void Close()
        {
            // Completing a channel alone still lets a slow reader drain stale events.
            Closed = true;
            Events.Writer.TryComplete();
        }
    }

    internal long Generation
    {
        get
        {
            lock (_gate)
            {
                return _generation;
            }
        }
    }

    internal bool HasClients(long generation)
    {
        lock (_gate)
        {
            return generation == _generation && _clients.Count > 0;
        }
    }

    internal void Listening()
    {
        lock (_gate)
        {
            _ready.TrySetResult();
        }
    }

    internal void Disconnected()
    {
        lock (_gate)
        {
            CloseAllClientsLocked();
            if (_ready.Task.IsCompleted)
            {
                _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
            }
        }
    }

    internal void CloseAllClients(long generation)
    {
        lock (_gate)
        {
            if (generation == _generation)
            {
                CloseAllClientsLocked();
            }
        }
    }

    private void CloseAllClientsLocked()
    {
        _generation++;
        foreach (var client in _clients)
        {
            client.Close();
        }
        _clients.Clear();
    }

    internal void PublishSignal(string eventName) =>
        Publish(null, new SseItem<string>("{}", eventName), null);

    internal void PublishNotification(Guid recipient, string json, long generation) =>
        Publish(recipient, new SseItem<string>(json, "notification_created"), generation);

    private void Publish(Guid? recipient, SseItem<string> item, long? generation)
    {
        lock (_gate)
        {
            // A batch read can finish after the listener has reconnected.
            if (generation.HasValue && generation != _generation)
            {
                return;
            }

            foreach (var client in _clients)
            {
                if (
                    (recipient is null || client.UserId == recipient)
                    && !client.Events.Writer.TryWrite(item)
                )
                {
                    client.Close();
                }
            }
        }
    }

    private async Task<bool> TrySubscribeAsync(Client client, CancellationToken ct)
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
                        _clients.Add(client);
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

    internal async IAsyncEnumerable<SseItem<string>> ReadEventsAsync(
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
        var client = new Client(userId);
        try
        {
            if (!await TrySubscribeAsync(client, ct) || client.Closed)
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
            var available = client.Events.Reader.WaitToReadAsync(ct).AsTask();
            while (!client.Closed && !ct.IsCancellationRequested)
            {
                var (hasNext, item, nextPing, nextAvailable) = await WaitNextItemAsync(
                    client.Events.Reader,
                    timer,
                    ping,
                    available,
                    ct
                );
                if (!hasNext || client.Closed)
                {
                    break;
                }

                // Recheck on heartbeats and before sending private data, including across replicas.
                if (session is not null && item.EventType is "ping" or "notification_created")
                {
                    if (!await IsActiveAsync(session.TokenHash, ct) || client.Closed)
                    {
                        break;
                    }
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
