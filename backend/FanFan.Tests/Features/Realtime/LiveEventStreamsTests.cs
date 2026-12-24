using FanFan.Api.Data;
using FanFan.Api.Features.Realtime;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace FanFan.Tests;

public sealed class LiveEventStreamsTests
{
    [Fact]
    public async Task OverflowEndsSlowStreamWithoutDrainingBufferedEvents()
    {
        await using var services = new ServiceCollection().BuildServiceProvider();
        var streams = new LiveEventStreams(services.GetRequiredService<IServiceScopeFactory>());
        streams.Listening();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await using var slow = streams
            .ReadEventsAsync(null, default, timeout.Token)
            .GetAsyncEnumerator();
        Assert.True(await slow.MoveNextAsync());

        await using var fast = streams
            .ReadEventsAsync(null, default, timeout.Token)
            .GetAsyncEnumerator();
        Assert.True(await fast.MoveNextAsync());

        for (var i = 0; i <= LiveEventStreams.ClientCapacity; i++)
        {
            streams.PublishSignal("schedule_updated");
            Assert.True(await fast.MoveNextAsync());
            Assert.Equal("schedule_updated", fast.Current.EventType);
        }

        Assert.False(await slow.MoveNextAsync());
        Assert.False(timeout.IsCancellationRequested);
    }

    [Fact]
    public async Task DisconnectDiscardsBufferedEventsAndRejectsLateBatchResultsAndFailures()
    {
        await using var services = new ServiceCollection().BuildServiceProvider();
        var streams = new LiveEventStreams(services.GetRequiredService<IServiceScopeFactory>());
        streams.Listening();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await using var previous = streams
            .ReadEventsAsync(null, default, timeout.Token)
            .GetAsyncEnumerator();
        Assert.True(await previous.MoveNextAsync());
        var generation = streams.Generation;
        streams.PublishSignal("config_updated");
        streams.Disconnected();
        Assert.False(await previous.MoveNextAsync());

        var session = new AuthSessionEntity { UserId = Guid.NewGuid(), TokenHash = "test" };
        await using var current = streams
            .ReadEventsAsync(session, default, timeout.Token)
            .GetAsyncEnumerator();
        var handshake = current.MoveNextAsync().AsTask();
        Assert.False(handshake.IsCompleted);
        streams.Listening();
        Assert.True(await handshake);
        Assert.Equal("connection_established", current.Current.EventType);

        streams.PublishNotification(session.UserId, "{}", generation);
        streams.CloseAllClients(generation);
        streams.PublishSignal("schedule_updated");
        Assert.True(await current.MoveNextAsync());
        Assert.Equal("schedule_updated", current.Current.EventType);
    }

    [Fact]
    public async Task QueuedBatchFromPreviousListenerIsSkippedBeforeDatabaseAccess()
    {
        var databaseRequested = false;
        await using var services = new ServiceCollection()
            .AddScoped<FanFanDbContext>(_ =>
            {
                databaseRequested = true;
                throw new InvalidOperationException("Stale batch reached the database.");
            })
            .BuildServiceProvider();
        var scopes = services.GetRequiredService<IServiceScopeFactory>();
        var streams = new LiveEventStreams(scopes);
        var dispatcher = new NotificationBatchDispatcher(
            scopes,
            streams,
            NullLogger<LiveEvents>.Instance
        );
        streams.Listening();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await using var previous = streams
            .ReadEventsAsync(null, default, timeout.Token)
            .GetAsyncEnumerator();
        Assert.True(await previous.MoveNextAsync());
        dispatcher.Enqueue(Guid.NewGuid());
        streams.Disconnected();
        streams.Listening();
        await using var current = streams
            .ReadEventsAsync(null, default, timeout.Token)
            .GetAsyncEnumerator();
        Assert.True(await current.MoveNextAsync());

        dispatcher.Complete();
        await dispatcher.RunAsync(timeout.Token);
        Assert.False(databaseRequested);
        streams.PublishSignal("config_updated");
        Assert.True(await current.MoveNextAsync());
        Assert.Equal("config_updated", current.Current.EventType);
    }
}
