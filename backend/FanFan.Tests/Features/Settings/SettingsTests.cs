using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FanFan.Api.Common;
using FanFan.Api.Data;
using FanFan.Api.Features.Realtime;
using FanFan.Api.Features.Settings;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FanFan.Tests;

public sealed class SettingsTests(PostgresFixture database)
{
    [Fact]
    public async Task PublicConfigSharesReadsAndRefreshesOnScheduleChangesAcrossReplicas()
    {
        await using var app = await database.CreateAppAsync();
        await using var replica = app.WithWebHostBuilder(_ => { });
        using var visitor = replica.CreateClient();
        using var editor = app.CreateClient();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var ct = timeout.Token;
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        var user = new UserEntity { Username = "ScheduleEditor" };
        user.Permissions.Add(new UserPermissionEntity { Permission = Permissions.ScheduleSetup });
        db.Users.Add(user);
        await TestUser.SignInAsync(db, editor, user, Guid.NewGuid().ToString("N"));

        using var stream = new StreamReader(await visitor.GetStreamAsync("/events", ct));
        await ReadFrameAsync(stream, "connection_established", ct);
        var cache = replica.Services.GetRequiredService<PublicConfigCache>();
        var reads = await Task.WhenAll(
            Enumerable.Range(0, 20).Select(_ => cache.ReadAsync(ct).AsTask())
        );
        Assert.All(reads, config => Assert.Same(reads[0], config));
        var before = await editor.GetFromJsonAsync<PublicConfigResponse>("/config", ct);
        Assert.Equivalent(reads[0], before, strict: true);
        var changeoverSeconds = reads[0].ScheduleChangeoverSeconds == 42 ? 43 : 42;
        using var updated = await editor.PatchAsJsonAsync(
            "/schedule/settings",
            new { changeoverSeconds },
            ct
        );
        Assert.Equal(HttpStatusCode.NoContent, updated.StatusCode);
        var expected = reads[0] with { ScheduleChangeoverSeconds = changeoverSeconds };
        Assert.Equivalent(
            expected,
            await editor.GetFromJsonAsync<PublicConfigResponse>("/config", ct),
            strict: true
        );
        await ReadFrameAsync(stream, "config_updated", ct);
        Assert.Equivalent(
            expected,
            await visitor.GetFromJsonAsync<PublicConfigResponse>("/config", ct),
            strict: true
        );
    }

    [Fact]
    public void FestivalRequiresPositiveDuration()
    {
        var start = DateTimeOffset.UnixEpoch;
        Assert.Throws<InvalidFestivalTimeRangeException>(() =>
            SettingsService.EnsureValidFestivalRange(start, start)
        );
    }

    [Fact]
    public async Task FreshDatabaseServesConfigAndProtectsChanges()
    {
        await using var app = await database.CreateAppAsync();
        using var client = app.CreateClient();
        var config = await client.GetFromJsonAsync<JsonElement>("/config");
        Assert.Equal(
            "Europe/Moscow",
            config.GetProperty("deployment").GetProperty("timezone").GetString()
        );
        var nextEdition = new
        {
            festivalStartsAt = new DateTimeOffset(2028, 4, 8, 10, 0, 0, TimeSpan.FromHours(3)),
            festivalEndsAt = new DateTimeOffset(2028, 4, 8, 20, 0, 0, TimeSpan.FromHours(3)),
        };
        using var deniedUpdate = await client.PatchAsJsonAsync("/settings", nextEdition);
        Assert.Equal(HttpStatusCode.Unauthorized, deniedUpdate.StatusCode);
        using var denied = await client.GetAsync("/settings");
        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        Assert.Equal("application/problem+json", denied.Content.Headers.ContentType?.MediaType);

        using var organizer = app.CreateClient();
        var user = new UserEntity { Username = "Organizer", Role = "organizer" };
        user.Permissions.Add(new UserPermissionEntity { Permission = Permissions.SettingsManage });
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        db.Users.Add(user);
        await TestUser.SignInAsync(db, organizer, user, Guid.NewGuid().ToString("N"));
        using var invalid = await organizer.PatchAsJsonAsync(
            "/settings",
            new { questMaxAward = 0 }
        );
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        var error = await invalid.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("VALIDATION_ERROR", error.GetProperty("code").GetString());
        foreach (
            var body in new[]
            {
                """{"questEnabled":null}""",
                """{"unknown":true}""",
                """{"festivalStartsAt":"2027-03-13T10:00:00"}""",
            }
        )
        {
            using var content = new StringContent(
                body,
                System.Text.Encoding.UTF8,
                "application/json"
            );
            using var rejected = await organizer.PatchAsync("/settings", content);
            Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        }

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var ct = timeout.Token;
        using (var initial = new StreamReader(await client.GetStreamAsync("/events", ct)))
        {
            await ReadFrameAsync(initial, "connection_established", ct);
        }

        using var reader = new StreamReader(await client.GetStreamAsync("/events", ct));
        var handshake = await ReadFrameAsync(reader, "connection_established", ct);
        Assert.False(handshake.GetProperty("authenticated").GetBoolean());
        Assert.NotEqual(Guid.Empty, handshake.GetProperty("connectionId").GetGuid());
        Assert.True(handshake.GetProperty("serverTime").TryGetDateTimeOffset(out _));

        using var privateReader = new StreamReader(await organizer.GetStreamAsync("/events", ct));
        var authenticated = await ReadFrameAsync(privateReader, "connection_established", ct);
        Assert.True(authenticated.GetProperty("authenticated").GetBoolean());
        var events = app.Services.GetRequiredService<LiveEventStreams>();
        events.PublishNotification(
            Guid.NewGuid(),
            JsonSerializer.Serialize(new { id = "other" }),
            events.Generation
        );
        events.PublishNotification(
            user.Id,
            JsonSerializer.Serialize(new { id = "mine" }),
            events.Generation
        );
        var notification = await ReadFrameAsync(privateReader, "notification_created", ct);
        Assert.Equal("mine", notification.GetProperty("id").GetString());

        using var updated = await organizer.PatchAsJsonAsync(
            "/settings",
            new { questMaxAward = 77 },
            ct
        );
        Assert.Equal(HttpStatusCode.NoContent, updated.StatusCode);
        await ReadFrameAsync(reader, "config_updated", ct);
        await ReadFrameAsync(privateReader, "config_updated", ct);
        var after = await client.GetFromJsonAsync<JsonElement>("/config");
        Assert.Equal(77, after.GetProperty("questMaxAward").GetInt32());
        Assert.Equal(
            config.GetProperty("questEnabled").GetBoolean(),
            after.GetProperty("questEnabled").GetBoolean()
        );

        using var rescheduled = await organizer.PatchAsJsonAsync("/settings", nextEdition, ct);
        Assert.Equal(HttpStatusCode.NoContent, rescheduled.StatusCode);
        await ReadFrameAsync(reader, "config_updated", ct);
        await ReadFrameAsync(privateReader, "config_updated", ct);

        using var logout = await organizer.PostAsync("/auth/logout", null, ct);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        events.PublishNotification(
            user.Id,
            JsonSerializer.Serialize(new { id = "after-logout" }),
            events.Generation
        );
        Assert.Null(await privateReader.ReadLineAsync(ct));

        await using var restarted = app.WithWebHostBuilder(_ => { });
        using var freshClient = restarted.CreateClient();
        var persisted = await freshClient.GetFromJsonAsync<JsonElement>("/config");
        Assert.Equal(
            nextEdition.festivalStartsAt,
            persisted.GetProperty("festivalStartsAt").GetDateTimeOffset()
        );
        Assert.Equal(
            nextEdition.festivalEndsAt,
            persisted.GetProperty("festivalEndsAt").GetDateTimeOffset()
        );
        Assert.Equal(77, persisted.GetProperty("questMaxAward").GetInt32());
    }

    private static async Task<JsonElement> ReadFrameAsync(
        StreamReader reader,
        string expected,
        CancellationToken ct
    )
    {
        while (true)
        {
            var name = await reader.ReadLineAsync(ct);
            var data = await reader.ReadLineAsync(ct);
            Assert.NotNull(data);
            Assert.StartsWith("data: ", data, StringComparison.Ordinal);
            Assert.Equal("", await reader.ReadLineAsync(ct));
            if (name != "event: ping")
            {
                Assert.Equal($"event: {expected}", name);
                return JsonSerializer.Deserialize<JsonElement>(data[6..]);
            }
        }
    }
}
