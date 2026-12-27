using System.Net;
using FanFan.Api.Data;
using FanFan.Api.Features.Auth;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FanFan.Tests;

public sealed partial class AccountTests
{
    [Fact]
    public async Task SessionCannotOutliveAbsoluteLimitEvenWhenExpiryIsLater()
    {
        await using var host = await CreateTestAppAsync();
        using var client = host.App.CreateClient();
        await using var scope = host.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        var user = new UserEntity { Username = "Older" };
        db.Users.Add(user);
        await TestUser.SignInAsync(db, client, user, Guid.NewGuid().ToString("N"));
        var session = await db.AuthSessions.SingleAsync();
        session.CreatedAt = DateTimeOffset.UtcNow.AddDays(-91);
        await db.SaveChangesAsync();
        using var expired = await client.GetAsync("/me");
        Assert.Equal(HttpStatusCode.Unauthorized, expired.StatusCode);
    }

    [Fact]
    public async Task SlidingSessionRenewalSurvivesConcurrentRevocationAndAvoidsDuplicateSetCookieOnLogout()
    {
        // PostgreSQL checks the login code against now() before the test advances session time.
        var clock = new ManualTimeProvider(DateTimeOffset.UtcNow);
        await using var host = await CreateTestAppAsync(clock: clock);
        using var client = host.App.CreateClient(
            new WebApplicationFactoryClientOptions { AllowAutoRedirect = false }
        );

        const string email = "sliding-session@example.org";
        using var reqCode = await client.PostAsJsonAsync("/auth/request-login-code", new { email });
        Assert.Equal(HttpStatusCode.NoContent, reqCode.StatusCode);
        using var loginRes = await client.PostAsJsonAsync(
            "/auth/login-with-code",
            new { email, code = host.Mail.GetCode(email) }
        );
        Assert.Equal(HttpStatusCode.NoContent, loginRes.StatusCode);
        var cookiePair = loginRes.Headers.GetValues("Set-Cookie").Single().Split(';')[0];
        var rawToken = cookiePair.Split('=', 2)[1];
        var tokenHash = SessionService.HashToken(rawToken);

        // Renewal starts in the last six hours of the session.
        clock.Advance(TimeSpan.FromDays(30) - TimeSpan.FromHours(3));

        using var meRes = await client.GetAsync("/me");
        Assert.Equal(HttpStatusCode.OK, meRes.StatusCode);
        Assert.Single(meRes.Headers.GetValues("Set-Cookie"));

        clock.Advance(TimeSpan.FromDays(30) - TimeSpan.FromHours(2));

        using var logoutRes = await client.PostAsync("/auth/logout", null);
        Assert.Equal(HttpStatusCode.NoContent, logoutRes.StatusCode);
        Assert.Equal("\"cookies\"", logoutRes.Headers.GetValues("Clear-Site-Data").Single());
        Assert.Single(logoutRes.Headers.GetValues("Set-Cookie"));

        using var replayClient = host.App.CreateClient();
        replayClient.DefaultRequestHeaders.Add("Cookie", cookiePair);
        using var replayRes = await replayClient.GetAsync("/me");
        Assert.Equal(HttpStatusCode.Unauthorized, replayRes.StatusCode);

        await using var scope = host.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        Assert.False(await db.AuthSessions.AnyAsync(s => s.TokenHash == tokenHash));
    }
}
