using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading.Channels;
using FanFan.Api.Common;
using FanFan.Api.Common.Identity;
using FanFan.Api.Data;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;

namespace FanFan.Api.Features.Realtime;

internal sealed class LiveEventStreams(IServiceScopeFactory scopes)
{
    internal const int ClientCapacity = 64;
    private readonly Lock _gate = new();
    private readonly HashSet<Client> _clients = [];
    private long _generation;
    private TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private sealed class Client(Guid? userId, CancellationTokenSource? close = null)
    {
        internal Guid? UserId { get; } = userId;
        internal Channel<SseItem<string>> Events { get; } =
            Channel.CreateBounded<SseItem<string>>(ClientCapacity);
        internal volatile bool Closed;

        internal void MarkClosed()
        {
            // Completing a channel alone still lets a slow reader drain stale events.
            Closed = true;
            Events.Writer.TryComplete();
        }

        internal void Cancel()
        {
            if (close is null)
            {
                return;
            }

            try
            {
                close.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // Stream exited and disposed its cancellation source before cancellation ran.
            }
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
        List<Client> closed;
        lock (_gate)
        {
            closed = DetachAllClientsLocked();
            if (_ready.Task.IsCompleted)
            {
                _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
            }
        }

        CancelClients(closed);
    }

    internal void CloseAllClients(long generation)
    {
        List<Client>? closed = null;
        lock (_gate)
        {
            if (generation == _generation)
            {
                closed = DetachAllClientsLocked();
            }
        }

        if (closed is not null)
        {
            CancelClients(closed);
        }
    }

    private List<Client> DetachAllClientsLocked()
    {
        _generation++;
        var closed = new List<Client>(_clients.Count);
        foreach (var client in _clients)
        {
            client.MarkClosed();
            closed.Add(client);
        }
        _clients.Clear();
        return closed;
    }

    private static void CancelClients(List<Client> clients)
    {
        foreach (var client in clients)
        {
            client.Cancel();
        }
    }

    internal void PublishSignal(SseEventName eventName) =>
        Publish(null, new SseItem<string>("{}", eventName.ToWireValue()), null);

    internal void PublishNotification(Guid recipient, string json, long generation) =>
        Publish(
            recipient,
            new SseItem<string>(json, SseEventName.NotificationCreated.ToWireValue()),
            generation
        );

    private void Publish(Guid? recipient, SseItem<string> item, long? generation)
    {
        List<Client>? overflowed = null;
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
                    client.MarkClosed();
                    (overflowed ??= []).Add(client);
                }
            }

            if (overflowed is not null)
            {
                foreach (var client in overflowed)
                {
                    _clients.Remove(client);
                }
            }
        }

        if (overflowed is not null)
        {
            CancelClients(overflowed);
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

    public IResult Stream(HttpContext context, IHostApplicationLifetime lifetime)
    {
        var session =
            context.User.Identity?.IsAuthenticated == true
                ? context.RequestServices.GetRequiredService<CurrentUserProvider>().Session
                : null;
        return new SseStreamResult(this, session, lifetime.ApplicationStopping);
    }

    private sealed class SseStreamResult(
        LiveEventStreams streams,
        AuthSessionEntity? session,
        CancellationToken applicationStopping
    ) : IResult
    {
        public async Task ExecuteAsync(HttpContext httpContext)
        {
            httpContext.Response.Headers.ContentType = "text/event-stream";
            httpContext.Response.Headers.CacheControl = "no-cache,no-store";
            httpContext.Response.Headers.ContentEncoding = "identity";
            httpContext.Response.Headers["X-Accel-Buffering"] = "no";
            httpContext.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();

            using var close = new CancellationTokenSource();
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(
                httpContext.RequestAborted,
                applicationStopping,
                close.Token
            );

            try
            {
                await SseFormatter.WriteAsync(
                    streams.ReadEventsCoreAsync(session, close, stop.Token),
                    httpContext.Response.Body,
                    stop.Token
                );
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                // Abort on the request flow when closing interrupted a stalled HTTP write.
                if (
                    close.IsCancellationRequested
                    && !httpContext.RequestAborted.IsCancellationRequested
                )
                {
                    httpContext.Abort();
                }
            }
        }
    }

    private async Task<bool> IsActiveAsync(string tokenHash, CancellationToken ct)
    {
        try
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
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return false;
        }
    }

    internal async IAsyncEnumerable<SseItem<string>> ReadEventsAsync(
        AuthSessionEntity? session,
        CancellationToken applicationStopping,
        [EnumeratorCancellation] CancellationToken requestAborted
    )
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(
            requestAborted,
            applicationStopping
        );
        await foreach (
            var item in ReadEventsCoreAsync(session, null, stop.Token).WithCancellation(stop.Token)
        )
        {
            yield return item;
        }
    }

    private async IAsyncEnumerable<SseItem<string>> ReadEventsCoreAsync(
        AuthSessionEntity? session,
        CancellationTokenSource? close,
        [EnumeratorCancellation] CancellationToken ct
    )
    {
        var userId = session?.UserId;
        var client = new Client(userId, close);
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
            yield return new SseItem<string>(
                handshake,
                SseEventName.ConnectionEstablished.ToWireValue()
            );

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
                if (
                    session is not null
                    && (
                        item.EventType == SseEventName.Ping.ToWireValue()
                        || item.EventType == SseEventName.NotificationCreated.ToWireValue()
                    )
                )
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
                    new SseItem<string>("{}", SseEventName.Ping.ToWireValue()),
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
