using FanFan.Api.Configuration;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace FanFan.Tests;

internal sealed class FanFanWebApplicationFactory(PostgresFixture database)
    : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureTestServices(services =>
            services.PostConfigure<DatabaseOptions>(options =>
            {
                options.Host = database.Container.Hostname;
                options.Port = database.Container.GetMappedPublicPort(5432);
                options.User = "postgres";
                options.Name = "postgres";
                options.Password = "postgres";
            })
        );
    }
}
