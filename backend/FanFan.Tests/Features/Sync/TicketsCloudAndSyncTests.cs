using System.IO.Pipelines;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FanFan.Api.Cli;
using FanFan.Api.Common;
using FanFan.Api.Configuration;
using FanFan.Api.Data;
using FanFan.Api.Features.Auth;
using FanFan.Api.Features.Sync;
using FanFan.Api.Features.Users;
using FanFan.Api.Integrations.TicketsCloud;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using RichardSzalay.MockHttp;
using Xunit;

namespace FanFan.Tests;

public sealed class TicketsCloudAndSyncTests(PostgresFixture database)
{
    private sealed class FakeTicketsCloudClient : ITicketsCloudClient
    {
        public List<ExternalTicket> Tickets { get; } = [];
        public List<RevokedExternalTicket> Revoked { get; } = [];

        public async IAsyncEnumerable<ExternalTicket> FetchAllTicketsAsync(
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct
        )
        {
            await Task.Yield();
            foreach (var ticket in Tickets)
            {
                yield return ticket;
            }
        }

        public async IAsyncEnumerable<RevokedExternalTicket> FetchRevokedTicketsAsync(
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct
        )
        {
            await Task.Yield();
            foreach (var item in Revoked)
            {
                yield return item;
            }
        }

        public Task<IReadOnlyList<ExternalTicket>> FetchOrderTicketsAsync(
            string orderId,
            CancellationToken ct
        ) => Task.FromResult<IReadOnlyList<ExternalTicket>>([]);
    }

    private static WebApplicationFactory<Program> CreateApp(
        WebApplicationFactory<Program> root,
        ITicketsCloudClient fakeClient
    ) =>
        root.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
            {
                services.PostConfigure<FanFanOptions>(options =>
                {
                    options.Tcloud.ApiKey = "test-api-key";
                });
                services.RemoveAll<ITicketsCloudClient>();
                services.AddSingleton(fakeClient);
            })
        );

    private static async Task<HttpClient> SignInAsync(
        WebApplicationFactory<Program> app,
        params string[] permissions
    )
    {
        var client = app.CreateClient();
        var token = Guid.NewGuid().ToString("N");
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        var user = new UserEntity { Username = "s" + token[..12], Role = "organizer" };
        foreach (var permission in permissions)
        {
            user.Permissions.Add(new UserPermissionEntity { Permission = permission });
        }

        db.Users.Add(user);
        await TestUser.SignInAsync(db, client, user, token);
        return client;
    }

    [Fact]
    public async Task SyncLockContendsWithExistingWorkersAndReleasesOnCompletion()
    {
        await using var app = await database.CreateAppAsync();
        var tracker = app.Services.GetRequiredService<SyncRunTracker>();
        var source = app.Services.GetRequiredService<NpgsqlDataSource>();
        await using var connection = await source.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await using var acquire = connection.CreateCommand();
        acquire.CommandText =
            "SELECT pg_try_advisory_xact_lock(hashtextextended('sync:tcloud', 0))";
        Assert.Equal(true, await acquire.ExecuteScalarAsync());
        Assert.Null(
            await tracker.StartAsync(SyncSource.Tcloud, null, null, CancellationToken.None)
        );
        await transaction.RollbackAsync();

        await using var run = await tracker.StartAsync(
            SyncSource.Tcloud,
            null,
            null,
            CancellationToken.None
        );
        Assert.NotNull(run);
        Assert.Equal(false, await acquire.ExecuteScalarAsync());
        await run.FinishAsync("OK", CancellationToken.None);
        Assert.Equal(true, await acquire.ExecuteScalarAsync());
    }

    [Fact]
    public async Task TicketsCloudClientRetriesTransientErrorsAndHandles404Order()
    {
        using var handler = new MockHttpMessageHandler();
        const string orders = "https://ticketscloud.com/v2/resources/orders";
        handler
            .Expect(HttpMethod.Get, orders)
            .WithHeaders("Authorization", "key secret-key")
            .WithQueryString("page", "1")
            .Respond(
                HttpStatusCode.TooManyRequests,
                new Dictionary<string, string>(StringComparer.Ordinal) { ["Retry-After"] = "0" },
                new StringContent("")
            );
        handler
            .Expect(HttpMethod.Get, orders)
            .WithHeaders("Authorization", "key secret-key")
            .WithQueryString("page", "1")
            .Respond(
                "application/json",
                """
                {"data":[{"id":"o1","status":"done","event":"e1","tickets":[{"id":"t1","barcode":"B1"},{"id":"t2","barcode":null}]}],
                "pagination":{"page":1,"page_size":200,"total":2}}
                """
            );
        handler
            .Expect(HttpMethod.Get, orders)
            .WithHeaders("Authorization", "key secret-key")
            .WithQueryString("page", "2")
            .Respond(
                "application/json",
                """
                {"data":[{"id":"o2","status":"cancelled","event":"e1","tickets":[{"id":"t3","barcode":"B3"}]}],
                "pagination":{"page":2,"page_size":200,"total":2}}
                """
            );
        handler
            .Expect(HttpMethod.Get, orders + "/missing")
            .WithHeaders("Authorization", "key secret-key")
            .Respond(HttpStatusCode.NotFound);

        await using var provider = BuildTicketsCloudProvider(handler);
        var client = provider.GetRequiredService<ITicketsCloudClient>();

        var tickets = new List<ExternalTicket>();
        await foreach (var item in client.FetchAllTicketsAsync(CancellationToken.None))
        {
            tickets.Add(item);
        }

        var only = Assert.Single(tickets);
        Assert.Equal("B1", only.Barcode);
        Assert.Empty(await client.FetchOrderTicketsAsync("missing", CancellationToken.None));
        handler.VerifyNoOutstandingExpectation();
    }

    [Fact]
    public async Task SyncEndpointsQueueRunPreventDuplicateAndCliRunsTcloud()
    {
        var fake = new FakeTicketsCloudClient();
        var barcode = "SYNC-" + Guid.NewGuid().ToString("N")[..6];
        fake.Tickets.Add(new ExternalTicket("sync-ord-1", "sync-tkt-1", barcode, "evt"));

        await using var root = await database.CreateAppAsync();
        await using var app = CreateApp(root, fake);
        using var anonymous = app.CreateClient();
        using var runner = await SignInAsync(app, Permissions.SyncRun);

        using var denied = await anonymous.GetAsync("/sync/sources");
        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);

        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
            // Insert a stale unfinished run to confirm RequestSync reaps it.
            db.SyncRuns.Add(
                new SyncRunEntity
                {
                    Id = Guid.CreateVersion7(),
                    Source = SyncSource.Tcloud,
                    Status = SyncRunStatus.Running,
                    CreatedAt = DateTimeOffset.UtcNow.AddHours(-2),
                    UpdatedAt = DateTimeOffset.UtcNow.AddHours(-2),
                }
            );
            await db.SaveChangesAsync();
        }

        using var queued = await runner.PostAsync("/sync/tcloud", null);
        Assert.Equal(HttpStatusCode.Accepted, queued.StatusCode);
        Assert.Equal("/api/sync/sources", queued.Headers.Location?.ToString());
        var run = await queued.Content.ReadFromJsonAsync<JsonElement>();
        var runId = run.GetProperty("id").GetGuid();

        var finished = false;
        string? lastStatus = null;
        string? lastError = null;
        for (var i = 0; i < 200; i++)
        {
            var sources = await runner.GetFromJsonAsync<JsonElement>("/sync/sources");
            var tcloud = sources
                .GetProperty("sources")
                .EnumerateArray()
                .Single(s => s.GetProperty("source").GetString() == "tcloud");
            var lastRun = tcloud.GetProperty("lastRun");
            if (
                lastRun.ValueKind == JsonValueKind.Object
                && lastRun.GetProperty("id").GetGuid() == runId
            )
            {
                lastStatus = lastRun.GetProperty("status").GetString();
                lastError = lastRun.GetProperty("error").GetString();
                if (lastStatus == "finished")
                {
                    Assert.True(tcloud.GetProperty("available").GetBoolean());
                    Assert.Contains(
                        "Новых билетов: 1",
                        lastRun.GetProperty("result").GetString(),
                        StringComparison.Ordinal
                    );
                    finished = true;
                    break;
                }

                if (lastStatus == "failed")
                {
                    break;
                }
            }

            await Task.Delay(100);
        }

        Assert.True(
            finished,
            $"Sync run did not finish (lastStatus={lastStatus}, lastError={lastError})."
        );

        // The worker publishes the finished status before releasing its lock. This
        // statement waits for release, then drops its own lock at implicit commit.
        var source = app.Services.GetRequiredService<NpgsqlDataSource>();
        await using (
            var wait = source.CreateCommand(
                "SELECT pg_advisory_xact_lock(hashtextextended('sync:tcloud', 0))"
            )
        )
        {
            await wait.ExecuteNonQueryAsync();
        }

        // CLI invocation runs cleanly and is idempotent.
        using var output = new StringWriter();
        using var error = new StringWriter();
        var exitCode = await OperatorCli.RunAsync(
            app.Services,
            ["sync", "tcloud"],
            output: output,
            error: error
        );
        Assert.Equal(0, exitCode);
        Assert.Contains("TicketsCloud sync finished", output.ToString(), StringComparison.Ordinal);

        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
            var finishedRuns = await db
                .SyncRuns.Where(r => r.Status == SyncRunStatus.Finished)
                .ToListAsync();
            Assert.NotNull(finishedRuns.Single(r => r.Id == runId).ByUserId);
            Assert.Null(finishedRuns.Single(r => r.Id != runId).ByUserId);
            Assert.Equal(1, await db.Tickets.CountAsync(t => t.Barcode == barcode));
        }

        // Active run conflict returns 409.
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
            db.SyncRuns.Add(
                new SyncRunEntity
                {
                    Id = Guid.CreateVersion7(),
                    Source = SyncSource.Tcloud,
                    Status = SyncRunStatus.Running,
                    CreatedAt = DateTimeOffset.UtcNow,
                    UpdatedAt = DateTimeOffset.UtcNow,
                }
            );
            await db.SaveChangesAsync();
        }

        using var conflict = await runner.PostAsync("/sync/tcloud", null);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        Assert.Equal(
            ErrorCodes.SyncAlreadyRunning,
            (await conflict.Content.ReadFromJsonAsync<JsonElement>())
                .GetProperty("code")
                .GetString()
        );
    }

    [Fact]
    public async Task TicketsCloudClientTimesOutWhenBodyStallsAfterHeaders()
    {
        var pipe = new Pipe();
        await using var body = pipe.Reader.AsStream();
        using var handler = new StubAsyncHttpHandler(
            (_, _, _) =>
                Task.FromResult(
                    new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(body) }
                )
        );
        await using var provider = BuildTicketsCloudProvider(
            handler,
            // Allow cold resilience pipeline startup before the response body stalls.
            clientTimeout: TimeSpan.FromSeconds(2)
        );
        var client = provider.GetRequiredService<ITicketsCloudClient>();
        using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        var error = await Assert.ThrowsAsync<TaskCanceledException>(() =>
            client.FetchOrderTicketsAsync("o1", guard.Token)
        );
        Assert.IsType<TimeoutException>(error.InnerException);
        Assert.False(guard.IsCancellationRequested);
        Assert.Equal(1, handler.Calls);
        await pipe.Writer.CompleteAsync();
    }

    [Fact]
    public async Task TicketsCloudClientRetriesTimeoutAndPropagatesCallerCancellation()
    {
        using var timeoutHandler = new StubAsyncHttpHandler(
            async (_, attempt, token) =>
            {
                if (attempt == 1)
                {
                    await Task.Delay(TimeSpan.FromSeconds(5), token);
                }

                return Json(
                    """{"data":{"id":"o1","status":"done","event":"e1","tickets":[{"id":"t1","barcode":"B1"}]}}"""
                );
            }
        );
        await using var timeoutProvider = BuildTicketsCloudProvider(
            timeoutHandler,
            attemptTimeout: TimeSpan.FromMilliseconds(50)
        );
        var client = timeoutProvider.GetRequiredService<ITicketsCloudClient>();

        var tickets = await client.FetchOrderTicketsAsync("o1", CancellationToken.None);
        Assert.Single(tickets);
        Assert.Equal(2, timeoutHandler.Calls);

        using var cts = new CancellationTokenSource();
        using var cancelHandler = new StubAsyncHttpHandler(
            async (_, _, token) =>
            {
                await cts.CancelAsync();
                token.ThrowIfCancellationRequested();
                return new HttpResponseMessage(HttpStatusCode.OK);
            }
        );
        await using var cancelProvider = BuildTicketsCloudProvider(cancelHandler);
        var cancelClient = cancelProvider.GetRequiredService<ITicketsCloudClient>();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            cancelClient.FetchOrderTicketsAsync("o1", cts.Token)
        );
        Assert.Equal(1, cancelHandler.Calls);
    }

    private static ServiceProvider BuildTicketsCloudProvider(
        HttpMessageHandler handler,
        TimeSpan? attemptTimeout = null,
        TimeSpan? clientTimeout = null
    )
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.Configure<FanFanOptions>(o => o.Tcloud.ApiKey = "secret-key");
        FanFan.Api.Bootstrap.IntegrationsRegistration.AddFanFanIntegrations(services);
        services
            .AddHttpClient<ITicketsCloudClient, TicketsCloudClient>(client =>
            {
                if (clientTimeout is { } timeout)
                {
                    client.Timeout = timeout;
                }
            })
            .ConfigurePrimaryHttpMessageHandler(() => handler);
        services.ConfigureAll<Microsoft.Extensions.Http.Resilience.HttpStandardResilienceOptions>(
            options =>
            {
                options.Retry.Delay = TimeSpan.Zero;
                if (attemptTimeout is { } timeout)
                {
                    options.AttemptTimeout.Timeout = timeout;
                }
            }
        );
        return services.BuildServiceProvider();
    }

    [Fact]
    public async Task Cosplay2ReportsUnavailableWhenUnconfigured()
    {
        var fake = new FakeTicketsCloudClient();
        await using var root = await database.CreateAppAsync();
        await using var app = CreateApp(root, fake);
        using var runner = await SignInAsync(app, Permissions.SyncRun);

        var sources = await runner.GetFromJsonAsync<JsonElement>("/sync/sources");
        var cosplay2 = sources
            .GetProperty("sources")
            .EnumerateArray()
            .Single(s => s.GetProperty("source").GetString() == "cosplay2");
        Assert.False(cosplay2.GetProperty("available").GetBoolean());
    }

    private sealed class StubAsyncHttpHandler(
        Func<HttpRequestMessage, int, CancellationToken, Task<HttpResponseMessage>> responder
    ) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            Calls++;
            return responder(request, Calls, cancellationToken);
        }
    }

    private static HttpResponseMessage Json(string body) =>
        new(HttpStatusCode.OK)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
}
