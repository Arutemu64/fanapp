using System.Threading.Channels;
using FanFan.Api.Configuration;
using FanFan.Api.Data;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;
using Wolverine;
using Wolverine.EntityFrameworkCore;
using Xunit;

namespace FanFan.Tests;

public sealed record ProbeJob(int Number);

public sealed record UniqueJob(int Number);

public sealed class ProbeResults
{
    public Channel<int> Completed { get; } = Channel.CreateUnbounded<int>();
    public DateTimeOffset? FailedAt { get; set; }
}

public static class ProbeJobHandler
{
    [Wolverine.Attributes.Deduplicated]
    public static void Handle(UniqueJob job, ProbeResults results) =>
        results.Completed.Writer.TryWrite(job.Number);

    public static void Handle(ProbeJob job, ProbeResults results)
    {
        if (job.Number == 3 && results.FailedAt is null)
        {
            results.FailedAt = DateTimeOffset.UtcNow;
            throw new InvalidOperationException("Fail once to exercise delayed retry");
        }

        results.Completed.Writer.TryWrite(job.Number);
    }
}

public sealed class BackgroundJobTests
{
    [Fact]
    public async Task OutboxHonorsRollbackAndRecoversScheduledWorkAfterRestart()
    {
        await using var db = new PostgreSqlBuilder(PostgresFixture.DatabaseImage)
            .WithDatabase("postgres")
            .WithUsername("postgres")
            .WithPassword("postgres")
            .Build();
        await db.StartAsync();
        var results = new ProbeResults();
        await using var root = new WebApplicationFactory<Program>();
        WebApplicationFactory<Program> Start() =>
            root.WithWebHostBuilder(builder =>
                builder.ConfigureTestServices(services =>
                {
                    services.PostConfigure<DatabaseOptions>(options =>
                    {
                        options.Host = db.Hostname;
                        options.Port = db.GetMappedPublicPort(5432);
                        options.Name = "postgres";
                        options.User = "postgres";
                        options.Password = "postgres";
                    });
                    services.AddSingleton(results);
                    services.ConfigureWolverine(options =>
                    {
                        options.Discovery.IncludeType(typeof(ProbeJobHandler));
                        options.LocalQueueFor<ProbeJob>().Sequential();
                        options.LocalQueueFor<UniqueJob>().Sequential();
                        options.Durability.ScheduledJobPollingTime = TimeSpan.FromMilliseconds(200);
                    });
                })
            );

        await using (var first = Start())
        {
            await using (var scope = first.Services.CreateAsyncScope())
            {
                var outbox = scope.ServiceProvider.GetRequiredService<
                    IDbContextOutbox<FanFanDbContext>
                >();
                await using var transaction =
                    await outbox.DbContext.Database.BeginTransactionAsync();
                await outbox.PublishAsync(new ProbeJob(-1));
                await outbox.DbContext.SaveChangesAsync();
                await transaction.RollbackAsync();
            }

            await using var committed = first.Services.CreateAsyncScope();
            var jobs = committed.ServiceProvider.GetRequiredService<
                IDbContextOutbox<FanFanDbContext>
            >();
            await jobs.ScheduleAsync(new ProbeJob(0), TimeSpan.FromSeconds(4));
            await jobs.SaveChangesAndFlushMessagesAsync();
        }

        Assert.False(results.Completed.Reader.TryPeek(out _));
        await using var second = Start();
        await using var restarted = second.Services.CreateAsyncScope();
        var bus = restarted.ServiceProvider.GetRequiredService<IMessageBus>();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var reader = results.Completed.Reader;
        Assert.Equal(0, await reader.ReadAsync(timeout.Token));
        for (var number = 1; number <= 3; number++)
        {
            await bus.PublishAsync(new ProbeJob(number));
        }

        Assert.Equal(1, await reader.ReadAsync(timeout.Token));
        Assert.Equal(2, await reader.ReadAsync(timeout.Token));
        Assert.Equal(3, await reader.ReadAsync(timeout.Token));
        Assert.True(DateTimeOffset.UtcNow - results.FailedAt >= TimeSpan.FromSeconds(1));

        await bus.PublishAsync(new UniqueJob(4), new DeliveryOptions { DeduplicationId = "first" });
        Assert.Equal(4, await reader.ReadAsync(timeout.Token));
        await bus.PublishAsync(new UniqueJob(4), new DeliveryOptions { DeduplicationId = "first" });
        await bus.PublishAsync(new UniqueJob(5), new DeliveryOptions { DeduplicationId = "next" });
        Assert.Equal(5, await reader.ReadAsync(timeout.Token));
    }
}
