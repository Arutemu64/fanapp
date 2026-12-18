using FanFan.Api.Configuration;
using FanFan.Api.Data;
using FanFan.Api.Jobs;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Wolverine.EntityFrameworkCore;

namespace FanFan.Api.Bootstrap;

internal static class PersistenceRegistration
{
    public static void AddFanFanPersistence(this IServiceCollection services)
    {
        services.AddSingleton(sp =>
            Npgsql.NpgsqlDataSource.Create(
                sp.GetRequiredService<IOptions<DatabaseOptions>>().Value.BuildConnectionString()
            )
        );
        services.AddDbContextWithWolverineIntegration<FanFanDbContext>(
            (sp, options) =>
            {
                options.UseNpgsql(sp.GetRequiredService<Npgsql.NpgsqlDataSource>());
            },
            BackgroundJobs.Schema
        );
        services.AddDataProtection();
        services.AddSingleton<PostgresDataProtectionXmlRepository>();
        services
            .AddOptions<KeyManagementOptions>()
            .Configure<PostgresDataProtectionXmlRepository>(
                (options, repository) =>
                {
                    options.XmlRepository = repository;
                }
            );
    }
}
