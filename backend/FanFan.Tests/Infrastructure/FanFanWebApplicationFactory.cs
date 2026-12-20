using FanFan.Api.Configuration;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;

namespace FanFan.Tests;

internal sealed class FanFanWebApplicationFactory(PostgreSqlContainer server, string name)
    : WebApplicationFactory<Program>
{
    protected override void ConfigureClient(HttpClient client)
    {
        base.ConfigureClient(client);
        client.DefaultRequestHeaders.Add("X-FanFan-Client", "web");
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureTestServices(services =>
            services.PostConfigure<DatabaseOptions>(options =>
            {
                options.Host = server.Hostname;
                options.Port = server.GetMappedPublicPort(5432);
                options.User = "postgres";
                options.Name = name;
                options.Password = "postgres";
                options.MigrateOnStartup = false;
            })
        );
    }

    public override async ValueTask DisposeAsync()
    {
        try
        {
            await base.DisposeAsync();
        }
        finally
        {
            await PostgresFixture.ExecuteAsync(
                server,
                $"DROP DATABASE IF EXISTS {name} WITH (FORCE)"
            );
        }
    }
}
