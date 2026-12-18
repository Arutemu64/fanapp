using System.Net;
using FanFan.Api.Configuration;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace FanFan.Tests;

public sealed class ConfigurationTests
{
    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public async Task NonDevelopmentDefaultsProtectCookiesAndDisableMigrationsAndOpenApi(string environment)
    {
        await using var app = CreateHost(environment);
        using var client = app.CreateClient();
        var options = app.Services.GetRequiredService<IOptions<FanFanOptions>>().Value;
        Assert.True(options.Web.CookieSecure);
        Assert.False(app.Services.GetRequiredService<IOptions<DatabaseOptions>>().Value.MigrateOnStartup);
        using var response = await client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData("Database:Password", "Database:Password")]
    [InlineData("Mail:Password", "Mail")]
    [InlineData("Web:PublicUrl", "Web:PublicUrl")]
    public async Task MissingSettingsFailBeforeMigration(string key, string expected)
    {
        await using var app = CreateHost("Production", new Dictionary<string, string?>
        {
            [key] = "",
            ["Database:MigrateOnStartup"] = "true",
        });
        var error = Assert.Throws<OptionsValidationException>(() => app.CreateClient());
        Assert.Contains(expected, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CommandLineOverridesDevelopmentDefaultsAndSupportsIndexedLists()
    {
        await using var app = CreateHost("Development", args:
        [
            "--Database:MigrateOnStartup=false",
            "--Web:PublicUrl=https://override.example",
            "--Web:CorsAllowOrigins:0=https://first.example",
            "--Web:CorsAllowOrigins:1=https://second.example",
        ]);
        var web = app.Services.GetRequiredService<IOptions<FanFanOptions>>().Value.Web;
        Assert.False(web.CookieSecure);
        Assert.Equal("https://override.example", web.PublicUrl);
        Assert.Equal(["https://first.example", "https://second.example"], web.GetCorsOrigins());
        Assert.False(app.Services.GetRequiredService<IOptions<DatabaseOptions>>().Value.MigrateOnStartup);
    }

    [Fact]
    public async Task TrustedProxiesAcceptIpAndCidrAndRejectInvalidEntries()
    {
        await using var validApp = CreateHost("Development", new Dictionary<string, string?>
        {
            ["Database:MigrateOnStartup"] = "false",
            ["Web:TrustedProxies:0"] = "172.18.0.1",
            ["Web:TrustedProxies:1"] = "172.16.0.0/12",
            ["Altcha:HmacKey"] = "0123456789abcdef0123456789abcdef",
        });
        var options = validApp.Services.GetRequiredService<IOptions<FanFanOptions>>().Value;
        Assert.True(options.Altcha.IsConfigured);
        Assert.Equal(2, options.Web.TrustedProxies.Count);

        await using var invalidApp = CreateHost("Production", new Dictionary<string, string?>
        {
            ["Web:TrustedProxies:0"] = "not-an-ip-or-cidr",
        });
        var error = Assert.Throws<OptionsValidationException>(() => invalidApp.CreateClient());
        Assert.Contains("Web:TrustedProxies", error.Message, StringComparison.Ordinal);
    }

    private static WebApplicationFactory<Program> CreateHost(
        string environment, Dictionary<string, string?>? overrides = null, string[]? args = null)
    {
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(environment);
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Database:Host"] = "127.0.0.1",
                    ["Database:Port"] = "1",
                    ["Database:Name"] = "test",
                    ["Database:Password"] = "test",
                    ["Web:PublicUrl"] = "https://test.example",
                    ["Mail:Host"] = "smtp.example",
                    ["Mail:Port"] = "587",
                    ["Mail:Username"] = "test",
                    ["Mail:Password"] = "test",
                    ["Mail:Sender"] = "test@example.org",
                });
                if (overrides is not null)
                {
                    config.AddInMemoryCollection(overrides);
                }

                if (args is not null)
                {
                    config.AddCommandLine(args);
                }
            });
        });
    }
}
