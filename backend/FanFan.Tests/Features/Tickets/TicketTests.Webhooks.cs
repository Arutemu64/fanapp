using System.Net;
using System.Text.Json;
using FanFan.Api.Common;
using FanFan.Api.Data;
using FanFan.Api.Integrations.TicketsCloud;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace FanFan.Tests;

public sealed partial class TicketTests
{
    [Fact]
    public async Task TCloudWebhookRejectsInvalidSecretAndImportsTicketsWithConfiguredRoles()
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

        await using var root = await database.CreateAppAsync();
        await using var app = CreateApp(root, fakeClient);
        var (manager, _) = await SignInAsync(app, "organizer", Permissions.TicketsManage);
        using var anonymous = app.CreateClient();
        using var _m = manager;

        foreach (var eventId in new[] { "", "   " })
        {
            await ExpectErrorAsync(
                await manager.PutAsJsonAsync(
                    "/tickets/tcloud-event-roles",
                    new { eventRoles = new[] { new { eventId, role = "participant" } } }
                ),
                HttpStatusCode.BadRequest,
                ErrorCodes.InvalidTcloudEventId
            );
        }

        using var saved = await manager.PutAsJsonAsync(
            "/tickets/tcloud-event-roles",
            new { eventRoles = new[] { new { eventId = " evt-part ", role = "participant" } } }
        );
        Assert.Equal(HttpStatusCode.NoContent, saved.StatusCode);

        var roles = await manager.GetFromJsonAsync<JsonElement>("/tickets/tcloud-event-roles");
        Assert.True(roles.GetProperty("available").GetBoolean());
        var entry = Assert.Single(roles.GetProperty("eventRoles").EnumerateArray());
        Assert.Equal("evt-part", entry.GetProperty("eventId").GetString());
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
                .GetProperty("newTicketsCount")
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
                .GetProperty("newTicketsCount")
                .GetInt32()
        );

        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        var imported = await db.Tickets.Where(t => t.TicketscloudOrderId == "ord-1").ToListAsync();
        Assert.Equal("participant", imported.Single(t => t.TicketscloudTicketId == "tkt-1").Role);
        Assert.Equal("visitor", imported.Single(t => t.TicketscloudTicketId == "tkt-2").Role);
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
                "eventId": "00000000000000000000000000000001",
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
}
