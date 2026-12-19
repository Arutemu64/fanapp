using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using FanFan.Api.Common;
using FanFan.Api.Configuration;
using FanFan.Api.Features.Realtime;
using FanFan.Api.Features.Settings;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;
using Xunit;

namespace FanFan.Tests;

public sealed class SettingsTests
{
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
        await using var db = new PostgreSqlBuilder(PostgresFixture.DatabaseImage)
            .WithDatabase("postgres")
            .WithUsername("postgres")
            .WithPassword("postgres")
            .Build();
        await db.StartAsync();
        await using var root = new WebApplicationFactory<Program>();
        await using var app = root.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
                services.PostConfigure<DatabaseOptions>(options =>
                {
                    options.Host = db.Hostname;
                    options.Port = db.GetMappedPublicPort(5432);
                    options.User = "postgres";
                    options.Name = "postgres";
                    options.Password = "postgres";
                })
            )
        );
        using var client = app.CreateClient();
        var config = await client.GetFromJsonAsync<JsonElement>("/config");
        Assert.Equal(
            "Europe/Moscow",
            config.GetProperty("deployment").GetProperty("timezone").GetString()
        );
        var nextEdition = new
        {
            festival_starts_at = new DateTimeOffset(2028, 4, 8, 10, 0, 0, TimeSpan.FromHours(3)),
            festival_ends_at = new DateTimeOffset(2028, 4, 8, 20, 0, 0, TimeSpan.FromHours(3)),
        };
        using var deniedUpdate = await client.PatchAsJsonAsync("/settings", nextEdition);
        Assert.Equal(HttpStatusCode.Unauthorized, deniedUpdate.StatusCode);
        using var denied = await client.GetAsync("/settings");
        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        Assert.Equal("application/problem+json", denied.Content.Headers.ContentType?.MediaType);

        await using var admin = app.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
                services
                    .AddAuthentication("Test")
                    .AddScheme<AuthenticationSchemeOptions, Organizer>("Test", _ => { })
            )
        );
        using var organizer = admin.CreateClient();
        using var invalid = await organizer.PatchAsJsonAsync(
            "/settings",
            new { quest_max_award = 0 }
        );
        Assert.Equal(HttpStatusCode.UnprocessableEntity, invalid.StatusCode);
        var error = await invalid.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("VALIDATION_ERROR", error.GetProperty("code").GetString());
        foreach (
            var body in new[]
            {
                """{"quest_enabled":null}""",
                """{"unknown":true}""",
                """{"festival_starts_at":"2027-03-13T10:00:00"}""",
            }
        )
        {
            using var content = new StringContent(
                body,
                System.Text.Encoding.UTF8,
                "application/json"
            );
            using var rejected = await organizer.PatchAsync("/settings", content);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, rejected.StatusCode);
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
        Assert.NotEqual(Guid.Empty, handshake.GetProperty("connection_id").GetGuid());
        Assert.True(handshake.GetProperty("server_time").TryGetDateTimeOffset(out _));

        using var privateReader = new StreamReader(await organizer.GetStreamAsync("/events", ct));
        var authenticated = await ReadFrameAsync(privateReader, "connection_established", ct);
        Assert.True(authenticated.GetProperty("authenticated").GetBoolean());
        var events = admin.Services.GetRequiredService<LiveEvents>();
        events.NotifyUser(Guid.NewGuid(), JsonSerializer.SerializeToElement(new { id = "other" }));
        events.NotifyUser(Organizer.Id, JsonSerializer.SerializeToElement(new { id = "mine" }));
        var notification = await ReadFrameAsync(privateReader, "notification_created", ct);
        Assert.Equal("mine", notification.GetProperty("id").GetString());

        using var updated = await organizer.PatchAsJsonAsync(
            "/settings",
            new { quest_max_award = 77 },
            ct
        );
        Assert.Equal(HttpStatusCode.NoContent, updated.StatusCode);
        await ReadFrameAsync(reader, "config_updated", ct);
        var after = await client.GetFromJsonAsync<JsonElement>("/config");
        Assert.Equal(77, after.GetProperty("quest_max_award").GetInt32());
        Assert.Equal(
            config.GetProperty("quest_enabled").GetBoolean(),
            after.GetProperty("quest_enabled").GetBoolean()
        );

        using var rescheduled = await organizer.PatchAsJsonAsync("/settings", nextEdition, ct);
        Assert.Equal(HttpStatusCode.NoContent, rescheduled.StatusCode);
        await ReadFrameAsync(reader, "config_updated", ct);

        await using var restarted = app.WithWebHostBuilder(_ => { });
        using var freshClient = restarted.CreateClient();
        var persisted = await freshClient.GetFromJsonAsync<JsonElement>("/config");
        Assert.Equal(
            nextEdition.festival_starts_at,
            persisted.GetProperty("festival_starts_at").GetDateTimeOffset()
        );
        Assert.Equal(
            nextEdition.festival_ends_at,
            persisted.GetProperty("festival_ends_at").GetDateTimeOffset()
        );
        Assert.Equal(77, persisted.GetProperty("quest_max_award").GetInt32());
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

    private sealed class Organizer(
        Microsoft.Extensions.Options.IOptionsMonitor<AuthenticationSchemeOptions> options,
        Microsoft.Extensions.Logging.ILoggerFactory logger,
        System.Text.Encodings.Web.UrlEncoder encoder
    ) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public static Guid Id { get; } = Guid.NewGuid();

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var identity = new ClaimsIdentity(
                [
                    new Claim(ClaimTypes.NameIdentifier, Id.ToString()),
                    new Claim(Permissions.ClaimType, Permissions.SettingsManage),
                ],
                "Test"
            );
            var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), "Test");
            return Task.FromResult(AuthenticateResult.Success(ticket));
        }
    }
}
