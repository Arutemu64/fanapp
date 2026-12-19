using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FanFan.Api.Common;
using FanFan.Api.Configuration;
using FanFan.Api.Data;
using FanFan.Api.Features.Auth;
using FanFan.Api.Features.Tickets;
using FanFan.Api.Integrations.TicketsCloud;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Xunit;

namespace FanFan.Tests;

public sealed class TicketTests(PostgresFixture database) : IClassFixture<PostgresFixture>
{
    private const string WebhookSecret = "test-tcloud-webhook-secret";

    private sealed class FakeTicketsCloudClient : ITicketsCloudClient
    {
        public Dictionary<string, IReadOnlyList<ExternalTicket>> Orders { get; } =
            new(StringComparer.Ordinal);

        public IAsyncEnumerable<ExternalTicket> FetchAllTicketsAsync(CancellationToken ct) =>
            AsyncEnumerable.Empty<ExternalTicket>();

        public IAsyncEnumerable<RevokedExternalTicket> FetchRevokedTicketsAsync(
            CancellationToken ct
        ) => AsyncEnumerable.Empty<RevokedExternalTicket>();

        public Task<IReadOnlyList<ExternalTicket>> FetchOrderTicketsAsync(
            string orderId,
            CancellationToken ct
        ) => Task.FromResult(Orders.TryGetValue(orderId, out var tickets) ? tickets : []);
    }

    private static WebApplicationFactory<Program> CreateApp(
        WebApplicationFactory<Program> root,
        ITicketsCloudClient? ticketsCloud = null
    ) =>
        root.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
            {
                services.PostConfigure<FanFanOptions>(options =>
                {
                    options.Tcloud.ApiKey = "test-tcloud-api-key";
                    options.Tcloud.WebhookSecret = WebhookSecret;
                });
                if (ticketsCloud is not null)
                {
                    services.RemoveAll<ITicketsCloudClient>();
                    services.AddSingleton(ticketsCloud);
                }
            })
        );

    private static async Task<(HttpClient Client, Guid UserId)> SignInAsync(
        WebApplicationFactory<Program> app,
        string role = "visitor",
        params string[] permissions
    )
    {
        var client = app.CreateClient();
        var token = Guid.NewGuid().ToString("N");
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        var user = new UserEntity { Username = "u" + token[..12], Role = role };
        foreach (var permission in permissions)
        {
            user.Permissions.Add(new UserPermissionEntity { Permission = permission });
        }

        db.Users.Add(user);
        await TestUser.SignInAsync(db, client, user, token);
        return (client, user.Id);
    }

    private static async Task ExpectErrorAsync(
        HttpResponseMessage response,
        HttpStatusCode status,
        string code
    )
    {
        using (response)
        {
            Assert.Equal(status, response.StatusCode);
            var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(code, problem.GetProperty("code").GetString());
        }
    }

    [Fact]
    public async Task TicketEndpointsEnforceAuthAndTicketsManagePermission()
    {
        await using var root = new FanFanWebApplicationFactory(database);
        await using var app = CreateApp(root);
        using var anonymous = app.CreateClient();
        var (visitor, _) = await SignInAsync(app);
        using var _v = visitor;

        await ExpectErrorAsync(
            await anonymous.GetAsync("/tickets"),
            HttpStatusCode.Unauthorized,
            ErrorCodes.UserNotAuthenticated
        );
        await ExpectErrorAsync(
            await anonymous.PostAsJsonAsync("/me/ticket", new { barcode = "FAN-AAAAAA" }),
            HttpStatusCode.Unauthorized,
            ErrorCodes.UserNotAuthenticated
        );

        await ExpectErrorAsync(
            await visitor.GetAsync("/tickets"),
            HttpStatusCode.Forbidden,
            ErrorCodes.AccessDenied
        );
        await ExpectErrorAsync(
            await visitor.PostAsJsonAsync(
                "/ticket-batches",
                new
                {
                    batch_id = Guid.CreateVersion7(),
                    role = "participant",
                    amount = 1,
                }
            ),
            HttpStatusCode.Forbidden,
            ErrorCodes.AccessDenied
        );
        await ExpectErrorAsync(
            await visitor.GetAsync("/tickets/tcloud-event-roles"),
            HttpStatusCode.Forbidden,
            ErrorCodes.AccessDenied
        );
        await ExpectErrorAsync(
            await visitor.PutAsJsonAsync(
                "/tickets/tcloud-event-roles",
                new { event_roles = Array.Empty<object>() }
            ),
            HttpStatusCode.Forbidden,
            ErrorCodes.AccessDenied
        );
    }

    [Fact]
    public async Task BatchGenerationIsIdempotentAndRejectsNonUuid7OrConflicts()
    {
        await using var root = new FanFanWebApplicationFactory(database);
        await using var app = CreateApp(root);
        var (manager, _) = await SignInAsync(app, "organizer", Permissions.TicketsManage);
        var (otherManager, _) = await SignInAsync(app, "organizer", Permissions.TicketsManage);
        using var _m1 = manager;
        using var _m2 = otherManager;

        await ExpectErrorAsync(
            await manager.PostAsJsonAsync(
                "/ticket-batches",
                new
                {
                    batch_id = Guid.NewGuid(),
                    role = "participant",
                    amount = 2,
                }
            ),
            HttpStatusCode.UnprocessableEntity,
            ErrorCodes.ValidationError
        );

        var batchId = Guid.CreateVersion7();
        using var created = await manager.PostAsJsonAsync(
            "/ticket-batches",
            new
            {
                batch_id = batchId,
                role = "participant",
                amount = 3,
            }
        );
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var firstBody = await created.Content.ReadFromJsonAsync<JsonElement>();
        var firstBarcodes = firstBody
            .GetProperty("barcodes")
            .EnumerateArray()
            .Select(e => e.GetString()!)
            .ToList();
        Assert.Equal(3, firstBarcodes.Count);
        Assert.All(firstBarcodes, b => Assert.StartsWith("FAN-", b, StringComparison.Ordinal));

        using var replay = await manager.PostAsJsonAsync(
            "/ticket-batches",
            new
            {
                batch_id = batchId,
                role = "participant",
                amount = 3,
            }
        );
        Assert.Equal(HttpStatusCode.Created, replay.StatusCode);
        var replayBarcodes = (await replay.Content.ReadFromJsonAsync<JsonElement>())
            .GetProperty("barcodes")
            .EnumerateArray()
            .Select(e => e.GetString()!)
            .ToList();
        Assert.Equal(firstBarcodes, replayBarcodes);

        // Payload mismatch returns 409.
        await ExpectErrorAsync(
            await manager.PostAsJsonAsync(
                "/ticket-batches",
                new
                {
                    batch_id = batchId,
                    role = "volunteer",
                    amount = 3,
                }
            ),
            HttpStatusCode.Conflict,
            ErrorCodes.TicketBatchAlreadyExists
        );

        // Different actor returns 409.
        await ExpectErrorAsync(
            await otherManager.PostAsJsonAsync(
                "/ticket-batches",
                new
                {
                    batch_id = batchId,
                    role = "participant",
                    amount = 3,
                }
            ),
            HttpStatusCode.Conflict,
            ErrorCodes.TicketBatchAlreadyExists
        );
    }

    [Fact]
    public async Task LinkTicketNormalizesCrockfordElevatesRoleAndPopulatesCurrentUser()
    {
        await using var root = new FanFanWebApplicationFactory(database);
        await using var app = CreateApp(root);
        var (manager, _) = await SignInAsync(app, "organizer", Permissions.TicketsManage);
        var (visitor, _) = await SignInAsync(app, "visitor");
        var (secondVisitor, _) = await SignInAsync(app, "visitor");
        using var _m = manager;
        using var _v1 = visitor;
        using var _v2 = secondVisitor;

        var barcode = "FAN-01ABCD";
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
            db.Tickets.Add(new TicketEntity { Barcode = barcode, Role = "participant" });
            db.Tickets.Add(
                new TicketEntity
                {
                    Barcode = "REVOKED-1",
                    Role = "volunteer",
                    RevokedAt = DateTimeOffset.UtcNow,
                }
            );
            await db.SaveChangesAsync();
        }

        await ExpectErrorAsync(
            await visitor.PostAsJsonAsync("/me/ticket", new { barcode = "DOES-NOT-EXIST" }),
            HttpStatusCode.NotFound,
            ErrorCodes.TicketNotFound
        );

        await ExpectErrorAsync(
            await visitor.PostAsJsonAsync("/me/ticket", new { barcode = "REVOKED-1" }),
            HttpStatusCode.Conflict,
            ErrorCodes.TicketRevoked
        );

        // Lowercase + O/I confusables fold to 0/1 for FAN- codes.
        using var linked = await visitor.PostAsJsonAsync(
            "/me/ticket",
            new { barcode = "  fan-oiabcd  " }
        );
        Assert.Equal(HttpStatusCode.NoContent, linked.StatusCode);

        var me = await visitor.GetFromJsonAsync<JsonElement>("/me");
        Assert.Equal("participant", me.GetProperty("role").GetString());
        Assert.Equal(barcode, me.GetProperty("ticket").GetProperty("barcode").GetString());
        Assert.Equal("participant", me.GetProperty("ticket").GetProperty("role").GetString());

        await ExpectErrorAsync(
            await secondVisitor.PostAsJsonAsync("/me/ticket", new { barcode }),
            HttpStatusCode.Conflict,
            ErrorCodes.TicketAlreadyUsed
        );

        await ExpectErrorAsync(
            await visitor.PostAsJsonAsync("/me/ticket", new { barcode = "REVOKED-1" }),
            HttpStatusCode.Conflict,
            ErrorCodes.UserAlreadyHasTicketLinked
        );
    }

    [Fact]
    public async Task ConcurrentClaimsAllowOnlyOneWinner()
    {
        await using var root = new FanFanWebApplicationFactory(database);
        await using var app = CreateApp(root);
        var (first, _) = await SignInAsync(app, "visitor");
        var (second, _) = await SignInAsync(app, "visitor");
        using var _1 = first;
        using var _2 = second;

        var barcode = "RACE-" + Guid.NewGuid().ToString("N")[..8];
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
            db.Tickets.Add(new TicketEntity { Barcode = barcode, Role = "volunteer" });
            await db.SaveChangesAsync();
        }

        var responses = await Task.WhenAll(
            first.PostAsJsonAsync("/me/ticket", new { barcode }),
            second.PostAsJsonAsync("/me/ticket", new { barcode })
        );

        try
        {
            Assert.Single(responses, r => r.StatusCode == HttpStatusCode.NoContent);
            var loser = Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Conflict);
            var problem = await loser.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(ErrorCodes.TicketAlreadyUsed, problem.GetProperty("code").GetString());
        }
        finally
        {
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }
    }

    [Fact]
    public async Task ListTicketsSearchesEscapedLikeAndPaginates()
    {
        await using var root = new FanFanWebApplicationFactory(database);
        await using var app = CreateApp(root);
        var (manager, _) = await SignInAsync(app, "organizer", Permissions.TicketsManage);
        using var _m = manager;

        var prefix = "SRCH_" + Guid.NewGuid().ToString("N")[..6];
        var baseTime = DateTimeOffset.UtcNow;
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
            db.Tickets.AddRange(
                new TicketEntity
                {
                    Barcode = prefix + "-1",
                    Role = "visitor",
                    CreatedAt = baseTime.AddSeconds(1),
                },
                new TicketEntity
                {
                    Barcode = prefix + "-2",
                    Role = "participant",
                    CreatedAt = baseTime.AddSeconds(2),
                },
                new TicketEntity
                {
                    Barcode = prefix + "-3",
                    Role = "volunteer",
                    CreatedAt = baseTime.AddSeconds(3),
                }
            );
            await db.SaveChangesAsync();
        }

        var page1 = await manager.GetFromJsonAsync<JsonElement>(
            $"/tickets?q={Uri.EscapeDataString(prefix)}&limit=2"
        );
        Assert.Equal(3, page1.GetProperty("total").GetInt32());
        var items1 = page1.GetProperty("tickets").EnumerateArray().ToList();
        Assert.Equal(2, items1.Count);
        Assert.Equal(prefix + "-3", items1[0].GetProperty("barcode").GetString());
        Assert.Equal(prefix + "-2", items1[1].GetProperty("barcode").GetString());
        var cursor = page1.GetProperty("next_cursor").GetString();
        Assert.NotNull(cursor);

        var page2 = await manager.GetFromJsonAsync<JsonElement>(
            $"/tickets?q={Uri.EscapeDataString(prefix)}&limit=2&cursor={Uri.EscapeDataString(cursor!)}"
        );
        var items2 = page2.GetProperty("tickets").EnumerateArray().ToList();
        Assert.Single(items2);
        Assert.Equal(prefix + "-1", items2[0].GetProperty("barcode").GetString());
        Assert.Equal(JsonValueKind.Null, page2.GetProperty("next_cursor").ValueKind);

        // Underscore in search is escaped and must not match arbitrary character.
        var nonMatch = await manager.GetFromJsonAsync<JsonElement>(
            $"/tickets?q={Uri.EscapeDataString(prefix.Replace('_', 'X'))}"
        );
        Assert.Equal(0, nonMatch.GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task TCloudEventRolesAndWebhookWorkWithConstantTimeCheck()
    {
        var fakeClient = new FakeTicketsCloudClient();
        fakeClient.Orders["ord-1"] =
        [
            new ExternalTicket(
                "ord-1",
                "tkt-1",
                "TC-1-" + Guid.NewGuid().ToString("N")[..6],
                "evt-part"
            ),
            new ExternalTicket(
                "ord-1",
                "tkt-2",
                "TC-2-" + Guid.NewGuid().ToString("N")[..6],
                "evt-other"
            ),
        ];

        await using var root = new FanFanWebApplicationFactory(database);
        await using var app = CreateApp(root, fakeClient);
        var (manager, _) = await SignInAsync(app, "organizer", Permissions.TicketsManage);
        using var anonymous = app.CreateClient();
        using var _m = manager;

        await ExpectErrorAsync(
            await manager.PutAsJsonAsync(
                "/tickets/tcloud-event-roles",
                new { event_roles = new[] { new { event_id = "   ", role = "participant" } } }
            ),
            HttpStatusCode.BadRequest,
            ErrorCodes.InvalidTcloudEventId
        );

        using var saved = await manager.PutAsJsonAsync(
            "/tickets/tcloud-event-roles",
            new { event_roles = new[] { new { event_id = " evt-part ", role = "participant" } } }
        );
        Assert.Equal(HttpStatusCode.NoContent, saved.StatusCode);

        var roles = await manager.GetFromJsonAsync<JsonElement>("/tickets/tcloud-event-roles");
        Assert.True(roles.GetProperty("available").GetBoolean());
        var entry = Assert.Single(roles.GetProperty("event_roles").EnumerateArray());
        Assert.Equal("evt-part", entry.GetProperty("event_id").GetString());
        Assert.Equal("participant", entry.GetProperty("role").GetString());

        using var badWebhook = await anonymous.PostAsJsonAsync(
            "/webhooks/tcloud/wrong-secret",
            new { data = new { id = "ord-1" } }
        );
        Assert.Equal(HttpStatusCode.NotFound, badWebhook.StatusCode);

        // Extra fields from TicketsCloud webhook are ignored.
        using var okWebhook = await anonymous.PostAsJsonAsync(
            $"/webhooks/tcloud/{WebhookSecret}",
            new { event_name = "order_done", data = new { id = "ord-1", extra = true } }
        );
        Assert.Equal(HttpStatusCode.OK, okWebhook.StatusCode);
        Assert.Equal(
            2,
            (await okWebhook.Content.ReadFromJsonAsync<JsonElement>())
                .GetProperty("new_tickets_count")
                .GetInt32()
        );

        // Replaying the webhook is idempotent.
        using var replayWebhook = await anonymous.PostAsJsonAsync(
            $"/webhooks/tcloud/{WebhookSecret}",
            new { data = new { id = "ord-1" } }
        );
        Assert.Equal(
            0,
            (await replayWebhook.Content.ReadFromJsonAsync<JsonElement>())
                .GetProperty("new_tickets_count")
                .GetInt32()
        );

        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        var imported = await db.Tickets.Where(t => t.TicketscloudOrderId == "ord-1").ToListAsync();
        Assert.Equal("participant", imported.Single(t => t.TicketscloudTicketId == "tkt-1").Role);
        Assert.Equal("visitor", imported.Single(t => t.TicketscloudTicketId == "tkt-2").Role);
    }

    [Fact]
    public async Task TicketImportBackfillsLegacyOrderIdAndSupportsResaleAndRevocation()
    {
        await using var root = new FanFanWebApplicationFactory(database);
        await using var app = CreateApp(root);

        var ticketId = "legacy-" + Guid.NewGuid().ToString("N")[..8];
        var legacyBarcode = "LEG-" + Guid.NewGuid().ToString("N")[..8];
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        var importer = scope.ServiceProvider.GetRequiredService<TicketImportService>();

        db.Tickets.Add(
            new TicketEntity
            {
                Barcode = legacyBarcode,
                Role = "visitor",
                TicketscloudTicketId = ticketId,
                TicketscloudOrderId = null,
            }
        );
        await db.SaveChangesAsync();

        // Matching legacy barcode fills in the order id without duplicating.
        var addedLegacy = await importer.ImportTicketAsync(
            new ExternalTicket("ord-legacy", ticketId, legacyBarcode, "evt"),
            UserRole.Visitor,
            refunded: false,
            CancellationToken.None
        );
        Assert.False(addedLegacy);
        await db.SaveChangesAsync();

        // Resale of same ticket id under a new order with new barcode inserts a new row.
        var resaleBarcode = "RES-" + Guid.NewGuid().ToString("N")[..8];
        var addedResale = await importer.ImportTicketAsync(
            new ExternalTicket("ord-resale", ticketId, resaleBarcode, "evt"),
            UserRole.Participant,
            refunded: false,
            CancellationToken.None
        );
        Assert.True(addedResale);
        await db.SaveChangesAsync();

        // Revoking original sale does not revoke the resale.
        Assert.True(
            await importer.RevokeTicketAsync(
                new RevokedExternalTicket("ord-legacy", ticketId),
                CancellationToken.None
            )
        );
        await db.SaveChangesAsync();

        var legacyRow = await db.Tickets.SingleAsync(t => t.Barcode == legacyBarcode);
        var resaleRow = await db.Tickets.SingleAsync(t => t.Barcode == resaleBarcode);
        Assert.Equal("ord-legacy", legacyRow.TicketscloudOrderId);
        Assert.NotNull(legacyRow.RevokedAt);
        Assert.Null(resaleRow.RevokedAt);
    }

    [Fact]
    public void WebhookLogRedactionRedactsSecretFromHostingScopes()
    {
        var inner = new LoggerExternalScopeProvider();
        var redacting = new RedactingScopeProvider(inner);

        using var _1 = redacting.Push(
            new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["RequestPath"] = "/webhooks/tcloud/super-secret-token",
                ["RequestId"] = "abc",
            }
        );
        using var _2 = redacting.Push("/webhooks/tcloud/another-secret?foo=1");

        var seen = new List<string>();
        redacting.ForEachScope(
            (scope, list) =>
            {
                list.Add(scope?.ToString() ?? string.Empty);
            },
            seen
        );

        Assert.DoesNotContain(seen, s =>
            s.Contains("super-secret-token", StringComparison.Ordinal)
        );
        Assert.DoesNotContain(seen, s => s.Contains("another-secret", StringComparison.Ordinal));
        Assert.Contains(seen, s =>
            s.Contains("/webhooks/tcloud/[redacted]", StringComparison.Ordinal)
        );
        Assert.Contains(seen, s => s.Contains("RequestId:abc", StringComparison.Ordinal));

        var sentryEvent = new Sentry.SentryEvent
        {
            TransactionName = "POST /webhooks/tcloud/event-secret",
            Message = new Sentry.SentryMessage
            {
                Formatted = "Failed /webhooks/tcloud/msg-secret",
                Message = "Failed /webhooks/tcloud/msg-secret",
            },
        };
        sentryEvent.Request.Url = "https://fan.example/api/webhooks/tcloud/url-secret?x=1";
        WebhookLogRedaction.RedactEvent(sentryEvent);
        Assert.Equal(
            "https://fan.example/api/webhooks/tcloud/[redacted]?x=1",
            sentryEvent.Request.Url
        );
        Assert.Equal("POST /webhooks/tcloud/[redacted]", sentryEvent.TransactionName);
        Assert.Equal("Failed /webhooks/tcloud/[redacted]", sentryEvent.Message.Formatted);

        var breadcrumb = WebhookLogRedaction.RedactBreadcrumb(
            new Sentry.Breadcrumb(
                "POST /webhooks/tcloud/crumb-secret",
                "http",
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["url"] = "https://fan.example/webhooks/tcloud/data-secret",
                }
            )
        );
        Assert.Equal("POST /webhooks/tcloud/[redacted]", breadcrumb.Message);
        Assert.Equal("https://fan.example/webhooks/tcloud/[redacted]", breadcrumb.Data!["url"]);

        using var txJson = JsonDocument.Parse(
            """
            {
                "event_id": "00000000000000000000000000000001",
                "transaction": "POST /webhooks/tcloud/{token}",
                "start_timestamp": "2026-01-01T00:00:00Z",
                "timestamp": "2026-01-01T00:00:01Z",
                "contexts": {
                    "trace": {
                        "trace_id": "00000000000000000000000000000002",
                        "span_id": "0000000000000003",
                        "op": "http.server"
                    }
                },
                "request": {
                    "url": "https://fan.example/webhooks/tcloud/tx-url-secret"
                },
                "spans": [
                    {
                        "trace_id": "00000000000000000000000000000002",
                        "span_id": "0000000000000004",
                        "start_timestamp": "2026-01-01T00:00:00Z",
                        "timestamp": "2026-01-01T00:00:01Z",
                        "op": "http",
                        "description": "POST /webhooks/tcloud/span-secret"
                    }
                ]
            }
            """
        );
        var tx = Sentry.SentryTransaction.FromJson(txJson.RootElement);
        WebhookLogRedaction.RedactTransaction(tx);
        Assert.Equal("https://fan.example/webhooks/tcloud/[redacted]", tx.Request.Url);
        Assert.Equal("POST /webhooks/tcloud/[redacted]", Assert.Single(tx.Spans).Description);

        var filter = new WebhookLogRedaction.ExpectedDomainExceptionFilter();
        Assert.True(filter.Filter(new AccessDeniedException()));
        Assert.True(filter.Filter(new OperationCanceledException()));
        Assert.False(filter.Filter(new InvalidOperationException("boom")));
    }

    [Fact]
    public async Task TicketImportSyncContinuesAndBackfillsLegacyAfterConcurrentDuplicateInsert()
    {
        var tag = Guid.NewGuid().ToString("N")[..8];
        var duplicateBarcode = "DUP-" + tag;
        var nextBarcode = "NXT-" + tag;
        var legacyBarcode = "LEG2-" + tag;
        var legacyTicketId = "leg2-tkt-" + tag;

        var fake = new ConcurrentDuplicateTicketsCloudClient(
            new ExternalTicket("race-ord-1-" + tag, "race-tkt-1-" + tag, duplicateBarcode, "evt"),
            new ExternalTicket("race-ord-2-" + tag, "race-tkt-2-" + tag, nextBarcode, "evt"),
            new ExternalTicket("race-ord-legacy-" + tag, legacyTicketId, legacyBarcode, "evt")
        );

        await using var root = new FanFanWebApplicationFactory(database);
        await using var app = CreateApp(root, fake);

        await using (var seedScope = app.Services.CreateAsyncScope())
        {
            var seedDb = seedScope.ServiceProvider.GetRequiredService<FanFanDbContext>();
            seedDb.Tickets.Add(
                new TicketEntity
                {
                    Barcode = legacyBarcode,
                    Role = "visitor",
                    TicketscloudTicketId = legacyTicketId,
                    TicketscloudOrderId = null,
                }
            );
            await seedDb.SaveChangesAsync();
        }

        // Insert the competing duplicate right before the batch SaveChanges commits to Postgres.
        var interceptor = new DuplicateRaceInterceptor(async () =>
        {
            await using var raceScope = app.Services.CreateAsyncScope();
            var raceDb = raceScope.ServiceProvider.GetRequiredService<FanFanDbContext>();
            raceDb.Tickets.Add(
                new TicketEntity
                {
                    Barcode = duplicateBarcode,
                    Role = "visitor",
                    TicketscloudOrderId = "race-ord-1-" + tag,
                    TicketscloudTicketId = "race-tkt-1-" + tag,
                }
            );
            await raceDb.SaveChangesAsync();
        });

        var options = new DbContextOptionsBuilder<FanFanDbContext>()
            .UseNpgsql(
                new DatabaseOptions
                {
                    Host = database.Container.Hostname,
                    Port = database.Container.GetMappedPublicPort(5432),
                    User = "postgres",
                    Name = "postgres",
                    Password = "postgres",
                }.BuildConnectionString()
            )
            .AddInterceptors(interceptor)
            .Options;

        await using var db = new FanFanDbContext(options);
        var importer = new TicketImportService(
            db,
            fake,
            TimeProvider.System,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<TicketImportService>.Instance
        );
        var result = await importer.SyncAllAsync(CancellationToken.None);

        Assert.True(
            interceptor.Injected,
            "Interceptor should have fired before batch SaveChanges."
        );
        Assert.Equal(1, result.NewTicketsCount);
        Assert.Equal(1, await db.Tickets.CountAsync(t => t.Barcode == duplicateBarcode));
        Assert.Equal(1, await db.Tickets.CountAsync(t => t.Barcode == nextBarcode));
        var legacyRow = await db.Tickets.SingleAsync(t => t.Barcode == legacyBarcode);
        Assert.Equal("race-ord-legacy-" + tag, legacyRow.TicketscloudOrderId);
    }

    private sealed class DuplicateRaceInterceptor(Func<Task> injectAsync) : SaveChangesInterceptor
    {
        public bool Injected { get; private set; }

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            if (!Injected)
            {
                Injected = true;
                await injectAsync();
            }

            return await base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }

    private sealed class ConcurrentDuplicateTicketsCloudClient(params ExternalTicket[] tickets)
        : ITicketsCloudClient
    {
        public async IAsyncEnumerable<ExternalTicket> FetchAllTicketsAsync(
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct
        )
        {
            await Task.Yield();
            foreach (var ticket in tickets)
            {
                yield return ticket;
            }
        }

        public IAsyncEnumerable<RevokedExternalTicket> FetchRevokedTicketsAsync(
            CancellationToken ct
        ) => AsyncEnumerable.Empty<RevokedExternalTicket>();

        public Task<IReadOnlyList<ExternalTicket>> FetchOrderTicketsAsync(
            string orderId,
            CancellationToken ct
        ) => Task.FromResult<IReadOnlyList<ExternalTicket>>([]);
    }
}
