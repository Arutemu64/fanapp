using FanFan.Api.Data;
using FanFan.Api.Features.Realtime;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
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
            streams.PublishSignal(SseEventName.ScheduleUpdated);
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
        streams.PublishSignal(SseEventName.ConfigUpdated);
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
        streams.PublishSignal(SseEventName.ScheduleUpdated);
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
        streams.PublishSignal(SseEventName.ConfigUpdated);
        Assert.True(await current.MoveNextAsync());
        Assert.Equal("config_updated", current.Current.EventType);
    }

    [Fact]
    public async Task OverflowInterruptsBlockedResponseWriteAndAbortsStream()
    {
        await using var services = new ServiceCollection().BuildServiceProvider();
        var streams = new LiveEventStreams(services.GetRequiredService<IServiceScopeFactory>());
        streams.Listening();

        using var requestCts = new CancellationTokenSource();
        var lifetimeFeature = new TrackingRequestLifetimeFeature(requestCts.Token);
        await using var blockingBody = new BlockingResponseStream();
        var httpContext = new DefaultHttpContext { RequestServices = services };
        httpContext.Features.Set<IHttpRequestLifetimeFeature>(lifetimeFeature);
        httpContext.Response.Body = blockingBody;

        var streamTask = streams
            .Stream(httpContext, new StubHostApplicationLifetime())
            .ExecuteAsync(httpContext);
        await blockingBody.FirstFlushCompleted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        using var fastTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await using var fast = streams
            .ReadEventsAsync(null, CancellationToken.None, fastTimeout.Token)
            .GetAsyncEnumerator();
        Assert.True(await fast.MoveNextAsync());

        blockingBody.BlockWrites();
        streams.PublishSignal(SseEventName.ScheduleUpdated);
        Assert.True(await fast.MoveNextAsync());
        Assert.Equal("schedule_updated", fast.Current.EventType);
        await blockingBody.WriteBlocked.Task.WaitAsync(TimeSpan.FromSeconds(5));

        for (var i = 0; i <= LiveEventStreams.ClientCapacity; i++)
        {
            streams.PublishSignal(SseEventName.ScheduleUpdated);
            Assert.True(await fast.MoveNextAsync());
            Assert.Equal("schedule_updated", fast.Current.EventType);
        }

        await streamTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(blockingBody.WriteCanceled);
        Assert.True(lifetimeFeature.Aborted);
        Assert.False(requestCts.IsCancellationRequested);
    }

    [Fact]
    public async Task DisconnectInterruptsBlockedResponseWriteAndAbortsStream()
    {
        await using var services = new ServiceCollection().BuildServiceProvider();
        var streams = new LiveEventStreams(services.GetRequiredService<IServiceScopeFactory>());
        streams.Listening();

        using var requestCts = new CancellationTokenSource();
        var lifetimeFeature = new TrackingRequestLifetimeFeature(requestCts.Token);
        await using var blockingBody = new BlockingResponseStream();
        var httpContext = new DefaultHttpContext { RequestServices = services };
        httpContext.Features.Set<IHttpRequestLifetimeFeature>(lifetimeFeature);
        httpContext.Response.Body = blockingBody;

        var streamTask = streams
            .Stream(httpContext, new StubHostApplicationLifetime())
            .ExecuteAsync(httpContext);
        await blockingBody.FirstFlushCompleted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        blockingBody.BlockWrites();
        streams.PublishSignal(SseEventName.ConfigUpdated);
        await blockingBody.WriteBlocked.Task.WaitAsync(TimeSpan.FromSeconds(5));

        streams.Disconnected();

        await streamTask.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(blockingBody.WriteCanceled);
        Assert.True(lifetimeFeature.Aborted);
        Assert.False(requestCts.IsCancellationRequested);
    }

    private sealed class StubHostApplicationLifetime : IHostApplicationLifetime
    {
        public CancellationToken ApplicationStarted => CancellationToken.None;
        public CancellationToken ApplicationStopping => CancellationToken.None;
        public CancellationToken ApplicationStopped => CancellationToken.None;

        public void StopApplication() { }
    }

    private sealed class TrackingRequestLifetimeFeature(CancellationToken requestAborted)
        : IHttpRequestLifetimeFeature
    {
        public CancellationToken RequestAborted { get; set; } = requestAborted;
        public bool Aborted { get; private set; }

        public void Abort() => Aborted = true;
    }

    private sealed class BlockingResponseStream : Stream
    {
        private volatile bool _blockWrites;

        public TaskCompletionSource FirstFlushCompleted { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource WriteBlocked { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool WriteCanceled { get; private set; }

        public void BlockWrites() => _blockWrites = true;

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => 0;

        public override long Position
        {
            get => 0;
            set => throw new NotSupportedException();
        }

        public override void Flush() => FirstFlushCompleted.TrySetResult();

        public override Task FlushAsync(CancellationToken cancellationToken)
        {
            FirstFlushCompleted.TrySetResult();
            return Task.CompletedTask;
        }

        public override int Read(byte[] buffer, int offset, int count) =>
            throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) =>
            throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) =>
            throw new NotSupportedException();

        public override Task WriteAsync(
            byte[] buffer,
            int offset,
            int count,
            CancellationToken cancellationToken
        ) => WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override async ValueTask WriteAsync(
            ReadOnlyMemory<byte> buffer,
            CancellationToken cancellationToken = default
        )
        {
            if (!_blockWrites)
            {
                return;
            }

            WriteBlocked.TrySetResult();
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                WriteCanceled = true;
                throw;
            }
        }
    }
}
