using FanFan.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FanFan.Tests;

public sealed class PostgresFixtureTests(PostgresFixture database)
{
    [Fact]
    public async Task CommittedChangesStayInTheirOwnClone()
    {
        await using var first = await database.CreateAppAsync();
        await using var firstScope = first.Services.CreateAsyncScope();
        var original = firstScope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        var settings = await original.FestivalSettings.SingleAsync(
            TestContext.Current.CancellationToken
        );
        var initial = settings.QuestEnabled;
        settings.QuestEnabled = !initial;
        await original.SaveChangesAsync(TestContext.Current.CancellationToken);

        await using var second = await database.CreateAppAsync();
        await using var secondScope = second.Services.CreateAsyncScope();
        var clone = secondScope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        var fresh = await clone.FestivalSettings.SingleAsync(TestContext.Current.CancellationToken);
        Assert.Equal(initial, fresh.QuestEnabled);
    }
}
