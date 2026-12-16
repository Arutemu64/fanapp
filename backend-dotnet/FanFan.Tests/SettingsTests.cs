using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using FanFan.Api.Common;
using FanFan.Api.Configuration;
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
        Assert.Throws<InvalidFestivalTimeRangeException>(() => SettingsService.EnsureValidFestivalRange(start, start));
    }

    [Fact]
    public async Task FreshDatabaseServesConfigAndProtectsChanges()
    {
        await using var db = new PostgreSqlBuilder("postgres:19.0-alpine@sha256:5ff02674c0b20dbb699e58729e56619dec69c9f3f691f303b629c0326f552c89")
            .WithDatabase("postgres").WithUsername("postgres").WithPassword("postgres").Build();
        await db.StartAsync();
        await using var root = new WebApplicationFactory<Program>();
        await using var app = root.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.PostConfigure<DatabaseOptions>(options =>
            {
                options.Host = db.Hostname;
                options.Port = db.GetMappedPublicPort(5432);
                options.User = "postgres";
                options.Name = "postgres";
                options.Password = "postgres";
            })));
        using var client = app.CreateClient();
        var config = await client.GetFromJsonAsync<JsonElement>("/config");
        Assert.Equal("Europe/Moscow", config.GetProperty("deployment").GetProperty("timezone").GetString());
        using var denied = await client.GetAsync("/settings");
        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        Assert.Equal("application/problem+json", denied.Content.Headers.ContentType?.MediaType);
        var spec = await client.GetFromJsonAsync<JsonElement>("/openapi/v1.json");
        CompareOperations(spec);

        await using var admin = app.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddAuthentication("Test").AddScheme<AuthenticationSchemeOptions, Organizer>("Test", _ => { })));
        using var organizer = admin.CreateClient();
        using var invalid = await organizer.PatchAsJsonAsync("/settings", new { quest_max_award = 0 });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, invalid.StatusCode);
        var error = await invalid.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("VALIDATION_ERROR", error.GetProperty("code").GetString());
        foreach (var body in new[] { """{"quest_enabled":null}""", """{"unknown":true}""", """{"festival_starts_at":"2027-03-13T10:00:00"}""" })
        {
            using var content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
            using var rejected = await organizer.PatchAsync("/settings", content);
            Assert.Equal(HttpStatusCode.UnprocessableEntity, rejected.StatusCode);
        }

        using var updated = await organizer.PatchAsJsonAsync("/settings", new { quest_max_award = 77 });
        Assert.Equal(HttpStatusCode.NoContent, updated.StatusCode);
        var after = await client.GetFromJsonAsync<JsonElement>("/config");
        Assert.Equal(77, after.GetProperty("quest_max_award").GetInt32());
        Assert.Equal(config.GetProperty("quest_enabled").GetBoolean(), after.GetProperty("quest_enabled").GetBoolean());
    }

    private static void CompareOperations(JsonElement document)
    {
        using var reference = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "openapi.json")));
        var schemas = document.GetProperty("components").GetProperty("schemas");
        var expected = reference.RootElement.GetProperty("components").GetProperty("schemas");
        string[] models = ["PublicConfigDTO", "PublicDeploymentDTO", "PublicNotificationsDTO", "AppSettingsDTO", "UpdateAppSettingsInput"];
        foreach (var model in models)
        {
            var actual = schemas.GetProperty(model.Replace("DTO", "Dto", StringComparison.Ordinal));
            Assert.Equal(Fields(expected.GetProperty(model)), Fields(actual));
        }

        var paths = document.GetProperty("paths");
        foreach (var route in new[] { "/config", "/settings", "/debug/health" })
        {
            foreach (var method in reference.RootElement.GetProperty("paths").GetProperty(route).EnumerateObject())
            {
                var operation = paths.GetProperty(route).GetProperty(method.Name);
                Assert.Equal(method.Value.GetProperty("operationId").GetString(), operation.GetProperty("operationId").GetString());
                foreach (var response in method.Value.GetProperty("responses").EnumerateObject())
                    Assert.True(operation.GetProperty("responses").TryGetProperty(response.Name, out _), route + response.Name);
            }
        }
    }

    private static string[] Fields(JsonElement schema) =>
        schema.GetProperty("properties").EnumerateObject().Select(field => field.Name).Order(StringComparer.Ordinal).ToArray();

    private sealed class Organizer(
        Microsoft.Extensions.Options.IOptionsMonitor<AuthenticationSchemeOptions> options,
        Microsoft.Extensions.Logging.ILoggerFactory logger,
        System.Text.Encodings.Web.UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var identity = new ClaimsIdentity([new Claim(Permissions.ClaimType, Permissions.SettingsManage)], "Test");
            var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), "Test");
            return Task.FromResult(AuthenticateResult.Success(ticket));
        }
    }
}
