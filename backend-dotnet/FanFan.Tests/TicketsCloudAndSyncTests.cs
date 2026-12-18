using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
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
using Xunit;

namespace FanFan.Tests;

public sealed class TicketsCloudAndSyncTests(AccountDatabaseFixture database)
    : IClassFixture<AccountDatabaseFixture>
{
    private sealed class StubHttpHandler(
        Func<HttpRequestMessage, int, HttpResponseMessage> responder
    ) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            Calls++;
            return Task.FromResult(responder(request, Calls));
        }
    }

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

    private WebApplicationFactory<Program> CreateApp(
        WebApplicationFactory<Program> root,
        ITicketsCloudClient fakeClient
    ) =>
        root.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
            {
                services.PostConfigure<DatabaseOptions>(options =>
                {
                    options.Host = database.Container.Hostname;
                    options.Port = database.Container.GetMappedPublicPort(5432);
                    options.User = "postgres";
                    options.Name = "postgres";
                    options.Password = "postgres";
                });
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
        db.AuthSessions.Add(
            new AuthSessionEntity
            {
                UserId = user.Id,
                TokenHash = SessionService.HashToken(token),
                ExpiresAt = DateTimeOffset.UtcNow.AddDays(1),
            }
        );
        await db.SaveChangesAsync();
        client.DefaultRequestHeaders.Add("Cookie", $"session_id={token}");
        return client;
    }

    [Fact]
    public async Task TicketsCloudClientRetriesTransientErrorsAndHandles404Order()
    {
        using var handler = new StubHttpHandler(
            (request, attempt) =>
            {
                Assert.Equal("key", request.Headers.Authorization?.Scheme);
                Assert.Equal("secret-key", request.Headers.Authorization?.Parameter);

                var path = request.RequestUri!.PathAndQuery;
                if (path.Contains("orders/missing", StringComparison.Ordinal))
                {
                    return new HttpResponseMessage(HttpStatusCode.NotFound);
                }

                if (attempt == 1)
                {
                    var retry = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
                    retry.Headers.RetryAfter =
                        new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.Zero);
                    return retry;
                }

                if (path.Contains("page=1", StringComparison.Ordinal))
                {
                    return Json(
                        """
                        {"data":[{"id":"o1","status":"done","event":"e1","tickets":[{"id":"t1","barcode":"B1"},{"id":"t2","barcode":null}]}],
                        "pagination":{"page":1,"page_size":200,"total":2}}
                        """
                    );
                }

                return Json(
                    """
                    {"data":[{"id":"o2","status":"cancelled","event":"e1","tickets":[{"id":"t3","barcode":"B3"}]}],
                    "pagination":{"page":2,"page_size":200,"total":2}}
                    """
                );
            }
        );

        using var http = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://ticketscloud.com/v2/"),
        };
        var opts = Options.Create(
            new FanFanOptions { Tcloud = new TcloudOptions { ApiKey = "secret-key" } }
        );
        var client = new TicketsCloudClient(
            http,
            opts,
            TimeProvider.System,
            NullLogger<TicketsCloudClient>.Instance
        );

        var tickets = new List<ExternalTicket>();
        await foreach (var item in client.FetchAllTicketsAsync(CancellationToken.None))
        {
            tickets.Add(item);
        }

        var only = Assert.Single(tickets);
        Assert.Equal("B1", only.Barcode);
        Assert.Equal(3, handler.Calls);
        Assert.Empty(await client.FetchOrderTicketsAsync("missing", CancellationToken.None));
    }

    [Fact]
    public async Task SyncEndpointsQueueRunPreventDuplicateAndCliRunsTcloud()
    {
        var fake = new FakeTicketsCloudClient();
        var barcode = "SYNC-" + Guid.NewGuid().ToString("N")[..6];
        fake.Tickets.Add(new ExternalTicket("sync-ord-1", "sync-tkt-1", barcode, "evt"));

        await using var root = new WebApplicationFactory<Program>();
        await using var app = CreateApp(root, fake);
        using var anonymous = app.CreateClient();
        using var runner = await SignInAsync(app, Permissions.SyncRun);

        using var denied = await anonymous.GetAsync("/sync/sources");
        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);

        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
            await db
                .SyncRuns.Where(r => r.Source == SyncSource.Tcloud && r.FinishedAt == null)
                .ExecuteDeleteAsync();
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
            var lastRun = tcloud.GetProperty("last_run");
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
    public async Task TicketsCloudClientRetriesTimeoutAndPropagatesCallerCancellation()
    {
        using var timeoutHandler = new StubAsyncHttpHandler(
            (_, attempt, _) =>
            {
                if (attempt == 1)
                {
                    return Task.FromException<HttpResponseMessage>(
                        new TaskCanceledException("Simulated timeout")
                    );
                }

                return Task.FromResult(
                    Json(
                        """{"data":{"id":"o1","status":"done","event":"e1","tickets":[{"id":"t1","barcode":"B1"}]}}"""
                    )
                );
            }
        );
        using var http = new HttpClient(timeoutHandler)
        {
            BaseAddress = new Uri("https://ticketscloud.com/v2/"),
        };
        var opts = Options.Create(
            new FanFanOptions { Tcloud = new TcloudOptions { ApiKey = "secret-key" } }
        );
        var client = new TicketsCloudClient(
            http,
            opts,
            TimeProvider.System,
            NullLogger<TicketsCloudClient>.Instance
        );

        var tickets = await client.FetchOrderTicketsAsync("o1", CancellationToken.None);
        Assert.Single(tickets);
        Assert.Equal(2, timeoutHandler.Calls);

        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        using var cancelHandler = new StubAsyncHttpHandler(
            (_, _, token) =>
                Task.FromException<HttpResponseMessage>(new OperationCanceledException(token))
        );
        using var cancelHttp = new HttpClient(cancelHandler)
        {
            BaseAddress = new Uri("https://ticketscloud.com/v2/"),
        };
        var cancelClient = new TicketsCloudClient(
            cancelHttp,
            opts,
            TimeProvider.System,
            NullLogger<TicketsCloudClient>.Instance
        );

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            cancelClient.FetchOrderTicketsAsync("o1", cts.Token)
        );
        Assert.Equal(1, cancelHandler.Calls);
    }

    [Fact]
    public async Task Cosplay2ReportsUnavailableWhenUnconfigured()
    {
        var fake = new FakeTicketsCloudClient();
        await using var root = new WebApplicationFactory<Program>();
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
