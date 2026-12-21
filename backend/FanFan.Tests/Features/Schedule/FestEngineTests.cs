using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using FanFan.Api.Common;
using FanFan.Api.Data;
using FanFan.Api.Features.Schedule;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using StandardWebhooks;
using Xunit;

namespace FanFan.Tests;

public sealed class FestEngineTests(PostgresFixture database)
{
    // Standard Webhooks public test secret.
    private const string TestSecret = "whsec_MfKQ9r8GKYqrTwjUPD8ILPZIo2LaLaSw"; // gitleaks:allow
    private const string WebhookPath = "/webhooks/festengine";
    private static readonly JsonSerializerOptions Json = FanFanJson.DefaultOptions;
    private static readonly DateTimeOffset Now = new(2026, 10, 27, 15, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("007", 7)]
    [InlineData("116", 116)]
    [InlineData("183a", 183)]
    [InlineData("brk", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void ParseNumberReadsLeadingDigits(string? raw, int? expected)
    {
        Assert.Equal(expected, FestEngineEvents.ParseNumber(raw));
    }

    [Theory]
    [InlineData("row.show", "track")]
    [InlineData("row.play", "dup")]
    public void ShowAndPlaySetCurrentForStageRows(string eventType, string rowType)
    {
        var evt = MakeEvent(eventType, new FestEngineRow("116", rowType));
        Assert.Equal(
            new StageConsoleActionInput(StageConsoleAction.SetCurrent, 116),
            FestEngineEvents.ToActionInput(evt)
        );
    }

    [Fact]
    public void CountdownShowAndUnknownEventsAreIgnored()
    {
        Assert.Null(
            FestEngineEvents.ToActionInput(
                MakeEvent("row.show", new FestEngineRow(null, "countdown"))
            )
        );
        Assert.Null(
            FestEngineEvents.ToActionInput(
                MakeEvent("row.updated", new FestEngineRow("116", "track"))
            )
        );
        Assert.Null(FestEngineEvents.ToActionInput(MakeEvent("row.skip", null)));
        Assert.Null(
            FestEngineEvents.ToActionInput(
                MakeEvent("row.move", new FestEngineRow("116", "track"), afterNum: "brk")
            )
        );
    }

    [Fact]
    public void CueStalenessAppliesOnlyToShowAndPlay()
    {
        var show = MakeEvent("row.show", new FestEngineRow("116", "track"));
        Assert.True(show.IsStale(Now.AddSeconds(61)));
        Assert.False(show.IsStale(Now.AddSeconds(59)));

        var skip = MakeEvent("row.skip", new FestEngineRow("116", "track"));
        Assert.False(skip.IsStale(Now.AddMinutes(9)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("whsec_")]
    [InlineData("whsec_A")]
    public void InvalidSecretFailsVerification(string? secret)
    {
        var now = DateTimeOffset.UtcNow;
        var signature = new Webhook(TestSecret).Sign("msg_1", now, "{}");
        Assert.False(
            FestEngineSignature.Verify(
                secret,
                "msg_1",
                now.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture),
                signature,
                "{}"u8
            )
        );
    }

    [Fact]
    public void SignatureMatchesPythonStandardWebhooks()
    {
        // Generated with Python standardwebhooks 1.4.2 over the original UTF-8 bytes.
        var signature = new Webhook(TestSecret).Sign(
            "msg_1",
            DateTimeOffset.FromUnixTimeSeconds(1800000000),
            """{"title": "Сцена 🎵"}"""
        );
        Assert.Equal("v1,VX3Mvx2s0TWl8K7AEzS55vKW5r+lw5xtrmmbE4QoJKs=", signature);
    }

    [Fact]
    public void VerificationPreservesOriginalUtf8AndRejectsMalformedBytes()
    {
        var now = DateTimeOffset.UtcNow;
        var timestamp = now.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        const string payload = """{"title": "Сцена 🎵"}""";
        var signature = new Webhook(TestSecret).Sign("msg_1", now, payload);
        var body = Encoding.UTF8.GetBytes(payload);
        Assert.True(
            FestEngineSignature.Verify(
                TestSecret,
                "msg_1",
                timestamp,
                "v1,bm90LWl0 " + signature,
                body
            )
        );
        Assert.False(
            FestEngineSignature.Verify(TestSecret, "msg_1", timestamp + ".1", signature, body)
        );
        Assert.False(FestEngineSignature.Verify(TestSecret, "msg_1", timestamp, signature, "{}"u8));
        var replacement = new Webhook(TestSecret).Sign("msg_1", now, "\uFFFD");
        Assert.False(
            FestEngineSignature.Verify(TestSecret, "msg_1", timestamp, replacement, [0xff])
        );
    }

    [Fact]
    public async Task SignedWebhookAppliesStageActionsAndHonorsGuards()
    {
        var clock = new ManualTimeProvider(DateTimeOffset.UtcNow);
        await using var root = await database.CreateAppAsync();
        await using var app = root.WithWebHostBuilder(builder =>
            builder
                .ConfigureTestServices(services => services.AddSingleton<TimeProvider>(clock))
                .ConfigureAppConfiguration(
                    (_, config) =>
                        config.AddInMemoryCollection(
                            new Dictionary<string, string?>(StringComparer.Ordinal)
                            {
                                ["FestEngine:WebhookSecret"] = TestSecret,
                            }
                        )
                )
        );

        Guid act1Id;
        Guid act2Id;
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
            var settings = await db.FestivalSettings.SingleAsync();
            settings.AnnouncementCooldownSeconds = 0;

            var act1 = new ScheduleEntryEntity
            {
                Type = ScheduleEntryType.Event,
                SortOrder = 1,
                Number = 101,
                Title = "First act",
                DurationSeconds = 180,
            };
            var act2 = new ScheduleEntryEntity
            {
                Type = ScheduleEntryType.Event,
                SortOrder = 2,
                Number = 102,
                Title = "Second act",
                DurationSeconds = 180,
            };
            db.ScheduleEntries.AddRange(act1, act2);
            await db.SaveChangesAsync();
            act1Id = act1.Id;
            act2Id = act2.Id;
        }

        using var client = app.CreateClient();

        // Bad signature returns 404.
        using var badContent = new StringContent("{}", Encoding.UTF8, "application/json");
        var bad = await client.PostAsync(WebhookPath, badContent);
        Assert.Equal(HttpStatusCode.NotFound, bad.StatusCode);

        // Malformed payload with valid signature returns 400.
        var malformedBody = Encoding.UTF8.GetBytes("{\"type\":\"row.show\"}");
        var malformed = await SendSignedAsync(client, malformedBody);
        Assert.Equal(HttpStatusCode.BadRequest, malformed.StatusCode);

        // Explicit null data with valid signature returns 400 instead of crashing.
        var nullDataBody = Encoding.UTF8.GetBytes(
            $$"""{"type":"row.skip","timestamp":"{{clock.GetUtcNow():O}}","data":null}"""
        );
        var nullData = await SendSignedAsync(client, nullDataBody);
        Assert.Equal(HttpStatusCode.BadRequest, nullData.StatusCode);

        // Stale cue returns stale without changing stage.
        var stale = await SendSignedAsync(
            client,
            BuildBody("row.show", clock.GetUtcNow().AddMinutes(-2), "101", "track")
        );
        Assert.Equal(HttpStatusCode.OK, stale.StatusCode);
        Assert.Equal(
            "stale",
            (await stale.Content.ReadFromJsonAsync<JsonElement>(Json))
                .GetProperty("status")
                .GetString()
        );

        // Ignored event returns ignored.
        var ignored = await SendSignedAsync(
            client,
            BuildBody("row.updated", clock.GetUtcNow(), "101", "track")
        );
        Assert.Equal(
            "ignored",
            (await ignored.Content.ReadFromJsonAsync<JsonElement>(Json))
                .GetProperty("status")
                .GetString()
        );

        // Signed show sets act 101 current via FestEngine.
        var updated = await SendSignedAsync(
            client,
            BuildBody("row.show", clock.GetUtcNow(), "101", "track")
        );
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        Assert.Equal(
            "updated",
            (await updated.Content.ReadFromJsonAsync<JsonElement>(Json))
                .GetProperty("status")
                .GetString()
        );

        // Replay returns unchanged.
        var unchanged = await SendSignedAsync(
            client,
            BuildBody("row.play", clock.GetUtcNow(), "101", "track")
        );
        Assert.Equal(
            "unchanged",
            (await unchanged.Content.ReadFromJsonAsync<JsonElement>(Json))
                .GetProperty("status")
                .GetString()
        );

        // Unknown act returns 404.
        var missing = await SendSignedAsync(
            client,
            BuildBody("row.show", clock.GetUtcNow(), "999", "track")
        );
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

        // Move act 101 after act 102, then unmove restores it.
        clock.Advance(TimeSpan.FromSeconds(1));
        var moved = await SendSignedAsync(
            client,
            BuildBody("row.move", clock.GetUtcNow(), "101", "track", afterNum: "102")
        );
        Assert.Equal(
            "updated",
            (await moved.Content.ReadFromJsonAsync<JsonElement>(Json))
                .GetProperty("status")
                .GetString()
        );

        clock.Advance(TimeSpan.FromSeconds(1));
        var unmoved = await SendSignedAsync(
            client,
            BuildBody("row.unmove", clock.GetUtcNow(), "101", "track", afterNum: "102")
        );
        Assert.Equal(
            "updated",
            (await unmoved.Content.ReadFromJsonAsync<JsonElement>(Json))
                .GetProperty("status")
                .GetString()
        );

        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
            var ordered = await db
                .ScheduleEntries.AsNoTracking()
                .OrderBy(e => e.SortOrder)
                .ToListAsync();
            Assert.Equal([act1Id, act2Id], ordered.Select(e => e.Id).ToArray());
            Assert.True(ordered[0].IsCurrent);

            var changes = await db.ScheduleChanges.AsNoTracking().ToListAsync();
            Assert.NotEmpty(changes);
            Assert.All(changes, c =>
            {
                Assert.Equal(ScheduleChangeOrigin.FestEngine, c.Origin);
                Assert.Null(c.UserId);
            });

            // A later manual move remains protected even after its editor was deleted.
            clock.Advance(TimeSpan.FromSeconds(1));
            db.ScheduleChanges.Add(
                new ScheduleChangeEntity
                {
                    ChangedEventId = act2Id,
                    Type = ScheduleChangeType.Moved,
                    Origin = ScheduleChangeOrigin.User,
                    CreatedAt = clock.GetUtcNow(),
                }
            );
            await db.SaveChangesAsync();
            clock.Advance(TimeSpan.FromSeconds(1));
            using var manual = await SendSignedAsync(
                client,
                BuildBody("row.unmove", clock.GetUtcNow(), "102", "track", afterNum: "101")
            );
            Assert.Equal(
                "unchanged",
                (await manual.Content.ReadFromJsonAsync<JsonElement>(Json))
                    .GetProperty("status")
                    .GetString()
            );

            using var admin = app.CreateClient();
            var manager = new UserEntity { Username = "Manager" };
            manager.Permissions.Add(
                new UserPermissionEntity { Permission = Permissions.SettingsManage }
            );
            db.Users.Add(manager);
            await TestUser.SignInAsync(db, admin, manager, Guid.NewGuid().ToString("N"));
            using var disable = await admin.PatchAsJsonAsync(
                "/settings",
                new { festEngineEnabled = false }
            );
            Assert.Equal(HttpStatusCode.NoContent, disable.StatusCode);
            var settings = await admin.GetFromJsonAsync<JsonElement>("/settings");
            Assert.False(settings.GetProperty("festEngineEnabled").GetBoolean());
        }

        var denied = await SendSignedAsync(
            client,
            BuildBody("row.skip", clock.GetUtcNow(), "102", "track")
        );
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
    }

    private static FestEngineEvent MakeEvent(
        string type,
        FestEngineRow? row,
        string? afterNum = null
    ) =>
        new()
        {
            Type = type,
            Timestamp = Now,
            Data = new FestEngineEventData(row, afterNum),
        };

    private static byte[] BuildBody(
        string type,
        DateTimeOffset timestamp,
        string num,
        string rowType,
        string? afterNum = null
    )
    {
        var payload = new
        {
            type,
            timestamp = timestamp.UtcDateTime.ToString("O"),
            data = new { row = new { num, row_type = rowType }, after_num = afterNum },
            unknown_field = "ignored",
        };
        return JsonSerializer.SerializeToUtf8Bytes(payload);
    }

    private static async Task<HttpResponseMessage> SendSignedAsync(HttpClient client, byte[] body)
    {
        var ts = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var sig = new Webhook(TestSecret).Sign(
            "msg_test",
            DateTimeOffset.FromUnixTimeSeconds(ts),
            Encoding.UTF8.GetString(body)
        );
        using var request = new HttpRequestMessage(HttpMethod.Post, WebhookPath)
        {
            Content = new ByteArrayContent(body),
        };
        request.Content.Headers.ContentType = new("application/json");
        request.Headers.Add("webhook-id", "msg_test");
        request.Headers.Add("webhook-timestamp", ts.ToString(CultureInfo.InvariantCulture));
        request.Headers.Add("webhook-signature", sig);
        return await client.SendAsync(request);
    }
}
