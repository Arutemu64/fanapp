using System.Net;
using FanFan.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FanFan.Tests;

public sealed class ReadinessTests(PostgresFixture database)
{
    [Fact]
    public async Task ReadinessChecksLiveSettingsEvenWhenPublicConfigIsCached()
    {
        await using var app = await database.CreateAppAsync();
        using var client = app.CreateClient();
        using var config = await client.GetAsync("/config");
        Assert.Equal(HttpStatusCode.OK, config.StatusCode);
        using var ready = await client.GetAsync("/debug/ready");
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);

        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        var settings = await db.FestivalSettings.SingleAsync();
        db.FestivalSettings.Remove(settings);
        await db.SaveChangesAsync();

        using var missing = await client.GetAsync("/debug/ready");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, missing.StatusCode);
        using var live = await client.GetAsync("/debug/health");
        Assert.Equal(HttpStatusCode.OK, live.StatusCode);

        db.FestivalSettings.Add(settings);
        await db.SaveChangesAsync();
        using var restored = await client.GetAsync("/debug/ready");
        Assert.Equal(HttpStatusCode.OK, restored.StatusCode);
    }
}
