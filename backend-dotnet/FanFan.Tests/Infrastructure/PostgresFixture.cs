using Testcontainers.PostgreSql;
using Xunit;

namespace FanFan.Tests;

public sealed class PostgresFixture : IAsyncLifetime
{
    internal const string DatabaseImage =
        "postgres:19.0-alpine@sha256:5ff02674c0b20dbb699e58729e56619dec69c9f3f691f303b629c0326f552c89";

    public PostgreSqlContainer Container { get; } =
        new PostgreSqlBuilder(DatabaseImage)
            .WithDatabase("postgres")
            .WithUsername("postgres")
            .WithPassword("postgres")
            .Build();

    public Task InitializeAsync() => Container.StartAsync();

    public Task DisposeAsync() => Container.DisposeAsync().AsTask();
}
