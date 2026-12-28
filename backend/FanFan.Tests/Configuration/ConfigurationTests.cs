using System.Net;
using System.Security.Cryptography;
using FanFan.Api.Bootstrap;
using FanFan.Api.Common;
using FanFan.Api.Configuration;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Wolverine;
using Xunit;

namespace FanFan.Tests;

public sealed class ConfigurationTests
{
    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public async Task NonDevelopmentDefaultsProtectCookiesAndDisableMigrationsAndOpenApi(
        string environment
    )
    {
        await using var app = CreateHost(environment);
        using var client = app.CreateClient();
        var options = app.Services.GetRequiredService<IOptions<FanFanOptions>>().Value;
        Assert.True(options.Web.CookieSecure);
        Assert.Equal(2592000, options.Web.SessionTtlSeconds);
        Assert.Equal(21600, options.Web.SessionTouchThresholdSeconds);
        Assert.Equal(10, options.Mail.Timeout);
        Assert.Equal("20 4 * * *", options.Scheduler.NotificationRetentionCron);
        Assert.Equal("30 4 * * *", options.Scheduler.ExpiredStateRetentionCron);
        Assert.False(
            app.Services.GetRequiredService<IOptions<DatabaseOptions>>().Value.MigrateOnStartup
        );
        using var response = await client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);

        using var health = await client.GetAsync("/debug/health");
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        Assert.Equal("""{"status":"healthy"}""", await health.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("Database:PoolSize", "0", "Database:PoolSize")]
    [InlineData("Database:MaxOverflow", "-1", "Database:MaxOverflow")]
    [InlineData("Database:MaxOverflow", "2147483647", "Database:MaxOverflow")]
    [InlineData("Web:PublicUrl", "http://example.org", "Web:PublicUrl")]
    [InlineData("Web:PublicUrl", "https://example.org/app", "Web:PublicUrl")]
    [InlineData("Client:Sentry:Dsn", "https://key:secret@example.org/1", "Client:Sentry:Dsn")]
    [InlineData("Client:Sentry:TracesSampleRate", "1.1", "Client:Sentry:TracesSampleRate")]
    [InlineData("Client:Umami:ScriptUrl", "javascript:alert(1)", "must be an HTTPS URL")]
    [InlineData("Client:Umami:WebsiteId", "missing-script", "Client:Umami:ScriptUrl")]
    [InlineData("Web:CookieSecure", "false", "Web:CookieSecure")]
    [InlineData("Web:SessionTtlSeconds", "0", "Web:SessionTtlSeconds")]
    [InlineData("Web:SessionTouchThresholdSeconds", "0", "Web:SessionTouchThresholdSeconds")]
    [InlineData("Web:SessionTouchThresholdSeconds", "2592000", "Web:SessionTouchThresholdSeconds")]
    [InlineData("Web:SecretKey", "weak", "Web:SecretKey")]
    [InlineData("Altcha:HmacKey", "weak", "Altcha:HmacKey")]
    [InlineData("Database:Password", "", "Database:Password")]
    [InlineData("Altcha:HmacKey", "", "Altcha:HmacKey")]
    [InlineData("Altcha:HmacKey", "replace-with-random-64-char-hex-string", "Altcha:HmacKey")]
    [InlineData("Web:SecretKey", "", "Web:SecretKey")]
    [InlineData("Mail:Password", "", "Mail")]
    [InlineData("Mail:Sender", "not-an-email", "Mail:Sender")]
    [InlineData("Mail:Timeout", "0", "Mail:Timeout")]
    [InlineData("Mail:Timeout", "301", "Mail:Timeout")]
    [InlineData("Web:PublicUrl", "", "Web:PublicUrl")]
    [InlineData("Web:TrustedProxies:0", "not-an-ip-or-cidr", "Web:TrustedProxies")]
    [InlineData(
        "Scheduler:NotificationRetentionCron",
        "not a cron",
        "Scheduler:NotificationRetentionCron"
    )]
    [InlineData(
        "Scheduler:ExpiredStateRetentionCron",
        "0 0 4 * * *",
        "Scheduler:ExpiredStateRetentionCron"
    )]
    public async Task InvalidProductionSettingsFailOnStartup(
        string key,
        string value,
        string expected
    )
    {
        // Own the host lifetime so a startup failure cannot race WebApplicationFactory disposal.
        var builder = Host.CreateApplicationBuilder(
            new HostApplicationBuilderSettings
            {
                EnvironmentName = Environments.Production,
                DisableDefaults = true,
            }
        );
        var settings = ValidSettings();
        settings[key] = value;
        builder.Configuration.AddJsonFile("appsettings.json").AddInMemoryCollection(settings);
        builder.Services.AddFanFanOptions(builder.Configuration);
        using var host = builder.Build();
        var error = await Assert.ThrowsAsync<OptionsValidationException>(() => host.StartAsync());
        Assert.Contains(expected, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CommandLineOverridesDevelopmentDefaultsAndSupportsIndexedLists()
    {
        await using var app = CreateHost(
            "Development",
            args:
            [
                "--Database:MigrateOnStartup=false",
                "--Web:PublicUrl=https://override.example",
                "--Web:CorsAllowOrigins:0=https://first.example",
                "--Web:CorsAllowOrigins:1=https://second.example",
            ]
        );
        var web = app.Services.GetRequiredService<IOptions<FanFanOptions>>().Value.Web;
        Assert.False(web.CookieSecure);
        Assert.Equal("https://override.example", web.PublicUrl);
        Assert.Equal(["https://first.example", "https://second.example"], web.GetCorsOrigins());
        Assert.False(
            app.Services.GetRequiredService<IOptions<DatabaseOptions>>().Value.MigrateOnStartup
        );
    }

    [Fact]
    public async Task TrustedProxiesAcceptIpAndCidr()
    {
        await using var validApp = CreateHost(
            "Development",
            new Dictionary<string, string?>(StringComparer.Ordinal)
            {
                ["Database:MigrateOnStartup"] = "false",
                ["Web:TrustedProxies:0"] = "172.18.0.1",
                ["Web:TrustedProxies:1"] = "172.16.0.0/12",
                ["Altcha:HmacKey"] = "0123456789abcdef0123456789abcdef",
            }
        );
        var options = validApp.Services.GetRequiredService<IOptions<FanFanOptions>>().Value;
        Assert.True(options.Altcha.IsConfigured);
        Assert.Equal(2, options.Web.TrustedProxies.Count);
    }

    [Theory]
    [InlineData("valid-id.1_2", true)]
    [InlineData("valid-id\n", false)]
    [InlineData("valid-id\r\nforged", false)]
    public async Task RequestContextMiddlewareRejectsNewlinesInRequestId(
        string incoming,
        bool shouldPreserve
    )
    {
        var context = new DefaultHttpContext();
        context.Request.Headers[RequestContextMiddlewareExtensions.RequestIdHeader] = incoming;
        var middleware = new RequestContextMiddleware(
            _ => Task.CompletedTask,
            NullLogger<RequestContextMiddleware>.Instance
        );

        await middleware.InvokeAsync(context);

        var actual = context.GetRequestId();
        Assert.NotNull(actual);
        if (shouldPreserve)
        {
            Assert.Equal(incoming, actual);
        }
        else
        {
            Assert.NotEqual(incoming, actual, StringComparer.Ordinal);
            Assert.DoesNotContain('\n', actual);
            Assert.DoesNotContain('\r', actual);
        }
    }

    private static Dictionary<string, string?> ValidSettings() =>
        new(StringComparer.Ordinal)
        {
            ["Database:Host"] = "127.0.0.1",
            ["Database:Port"] = "1",
            ["Database:Name"] = "test",
            ["Database:Password"] = "test",
            ["Web:PublicUrl"] = "https://test.example",
            ["Web:SecretKey"] = RandomNumberGenerator.GetHexString(64),
            ["Altcha:HmacKey"] = RandomNumberGenerator.GetHexString(64),
            ["Mail:Host"] = "smtp.example",
            ["Mail:Port"] = "587",
            ["Mail:Username"] = "test",
            ["Mail:Password"] = "test",
            ["Mail:Sender"] = "test@example.org",
        };

    private static WebApplicationFactory<Program> CreateHost(
        string environment,
        Dictionary<string, string?>? overrides = null,
        string[]? args = null
    )
    {
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            builder.ConfigureServices(services => services.DisableAllWolverineMessagePersistence());
            builder.ConfigureAppConfiguration(
                (_, config) =>
                {
                    config.AddInMemoryCollection(ValidSettings());
                    if (overrides is not null)
                    {
                        config.AddInMemoryCollection(overrides);
                    }

                    if (args is not null)
                    {
                        config.AddCommandLine(args);
                    }
                }
            );
        });
    }
}
