using FanFan.Api.Configuration;
using FanFan.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;
using Testcontainers.PostgreSql;

namespace FanFan.Tests;

public sealed class PostgresFixture : IAsyncDisposable
{
    private const string DatabaseImage =
        "postgres:19.0-alpine@sha256:5ff02674c0b20dbb699e58729e56619dec69c9f3f691f303b629c0326f552c89";
    private const string Template = "fanfan_template";

    private readonly Lazy<Task<PostgreSqlContainer>> _server = new(StartAsync);

    private static async Task<PostgreSqlContainer> StartAsync()
    {
        var server = new PostgreSqlBuilder(DatabaseImage)
            .WithDatabase(Template)
            .WithUsername("postgres")
            .WithPassword("postgres")
            .Build();
        try
        {
            await server.StartAsync();
            // PostgreSQL cannot clone a template with any open sessions, including idle pooled ones.
            var connection = new NpgsqlConnectionStringBuilder(server.GetConnectionString())
            {
                Pooling = false,
            };
            await using var services = new ServiceCollection()
                .AddDbContext<FanFanDbContext>(options =>
                    options.UseNpgsql(connection.ConnectionString)
                )
                .BuildServiceProvider();
            var initializer = new DatabaseInitializer(
                services.GetRequiredService<IServiceScopeFactory>(),
                Options.Create(new DatabaseOptions { MigrateOnStartup = true })
            );
            await initializer.StartingAsync(CancellationToken.None);
            return server;
        }
        catch
        {
            await server.DisposeAsync();
            throw;
        }
    }

    internal async Task<FanFanWebApplicationFactory> CreateAppAsync()
    {
        var server = await _server.Value;
        var name = $"test_{Guid.NewGuid():N}";
        await ExecuteAsync(server, $"CREATE DATABASE {name} TEMPLATE {Template}");
        return new FanFanWebApplicationFactory(server, name);
    }

    internal static async Task ExecuteAsync(PostgreSqlContainer server, string sql)
    {
        var connection = new NpgsqlConnectionStringBuilder(server.GetConnectionString())
        {
            Database = "postgres",
            Pooling = false,
        };
        await using var db = new NpgsqlConnection(connection.ConnectionString);
        await db.OpenAsync();
        await using var command = new NpgsqlCommand(sql, db);
        await command.ExecuteNonQueryAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (_server.IsValueCreated && _server.Value.IsCompletedSuccessfully)
        {
            var server = await _server.Value;
            await server.DisposeAsync();
        }
    }
}
