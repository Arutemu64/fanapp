using System.Net;
using System.Text.Json;
using FanFan.Api.Common;
using FanFan.Api.Data;
using FanFan.Api.Features.Realtime;
using FanFan.Api.Features.Users;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FanFan.Tests;

public sealed partial class AccountTests
{
    [Fact]
    public async Task OtpAttemptBudgetPersistsAcrossResendsAndSmtpFailureReleasesCooldown()
    {
        await using var host = await CreateTestAppAsync();
        using var client = host.App.CreateClient();
        await using var scope = host.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();

        const string email = "otp-budget@example.org";

        // 1. SMTP delivery failure returns 502 EMAIL_DELIVERY_FAILED and releases cooldown immediately.
        host.Mail.FailNext = true;
        using var failedMail = await client.PostAsJsonAsync(
            "/auth/request-login-code",
            new { email }
        );
        Assert.Equal(HttpStatusCode.BadGateway, failedMail.StatusCode);
        var failedBody = await failedMail.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(ErrorCodes.EmailDeliveryFailed, failedBody.GetProperty("code").GetString());

        // Immediate retry succeeds because cooldown lease was released on 502.
        using var firstReq = await client.PostAsJsonAsync(
            "/auth/request-login-code",
            new { email }
        );
        Assert.Equal(HttpStatusCode.NoContent, firstReq.StatusCode);
        Assert.Null(host.Mail.LastUsername);
        Assert.False(await db.Users.AnyAsync(u => u.Email == email));

        // 2. Submit 4 wrong guesses (budget is 5 per 15m).
        for (var i = 0; i < 4; i++)
        {
            using var wrong = await client.PostAsJsonAsync(
                "/auth/login-with-code",
                new { email, code = "000000" }
            );
            Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        }

        // Simulate waiting out the 60s resend cooldown and request a new code.
        await db.Cooldowns.Where(c => c.Key == $"email_code_request:{email}").ExecuteDeleteAsync();
        using var resend = await client.PostAsJsonAsync("/auth/request-login-code", new { email });
        Assert.Equal(HttpStatusCode.NoContent, resend.StatusCode);

        // 5th wrong guess still returns 400 INVALID_OTP_CODE; 6th wrong guess across the resend hits 429 TOO_MANY_OTP_ATTEMPTS!
        using var fifthWrong = await client.PostAsJsonAsync(
            "/auth/login-with-code",
            new { email, code = "000000" }
        );
        Assert.Equal(HttpStatusCode.BadRequest, fifthWrong.StatusCode);

        using var sixthWrong = await client.PostAsJsonAsync(
            "/auth/login-with-code",
            new { email, code = host.Mail.GetCode(email) }
        );
        Assert.Equal(HttpStatusCode.TooManyRequests, sixthWrong.StatusCode);
        Assert.True(sixthWrong.Headers.Contains("Retry-After"));
        var rateProblem = await sixthWrong.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(ErrorCodes.TooManyOtpAttempts, rateProblem.GetProperty("code").GetString());
        Assert.True(rateProblem.GetProperty("retryAfter").GetInt32() > 0);

        // Requesting a fresh code is NOT blocked by OTP consumption lockout.
        await db.Cooldowns.Where(c => c.Key == $"email_code_request:{email}").ExecuteDeleteAsync();
        using var freshReq = await client.PostAsJsonAsync(
            "/auth/request-login-code",
            new { email }
        );
        Assert.Equal(HttpStatusCode.NoContent, freshReq.StatusCode);

        // Expire the attempt window and sign in, then verify /me/email cooldown keys on target email (fixing a typo is immediate).
        await db
            .RateLimits.Where(r => r.Key == $"email_login:attempts:{email}")
            .ExecuteDeleteAsync();
        using var signedIn = await client.PostAsJsonAsync(
            "/auth/login-with-code",
            new { email, code = host.Mail.GetCode(email) }
        );
        Assert.Equal(HttpStatusCode.NoContent, signedIn.StatusCode);

        using var typoEmail = await client.PostAsJsonAsync(
            "/me/email",
            new { newEmail = "typo-target@example.org" }
        );
        Assert.Equal(HttpStatusCode.NoContent, typoEmail.StatusCode);

        using var correctedEmail = await client.PostAsJsonAsync(
            "/me/email",
            new { newEmail = "fixed-target@example.org" }
        );
        Assert.Equal(HttpStatusCode.NoContent, correctedEmail.StatusCode);
    }

    [Fact]
    public async Task EmailConfirmationOnlyWorksInTheRequestingSession()
    {
        await using var host = await CreateTestAppAsync();
        using var first = host.App.CreateClient();
        using var second = host.App.CreateClient();
        await using var scope = host.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        var user = new UserEntity { Username = "Visitor", Email = "old@example.org" };
        db.Users.Add(user);
        await TestUser.SignInAsync(db, first, user, Guid.NewGuid().ToString("N"));
        await TestUser.SignInAsync(db, second, user, Guid.NewGuid().ToString("N"));

        const string newEmail = "verified@example.org";
        using var request = await first.PostAsJsonAsync("/me/email", new { newEmail });
        Assert.Equal(HttpStatusCode.NoContent, request.StatusCode);
        var body = new { code = host.Mail.GetCode(newEmail) };
        using var wrong = await second.PostAsJsonAsync("/me/email/confirm", body);
        Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        using var confirmed = await first.PostAsJsonAsync("/me/email/confirm", body);
        Assert.Equal(HttpStatusCode.NoContent, confirmed.StatusCode);
        Assert.Equal(
            newEmail,
            (await db.Users.AsNoTracking().SingleAsync(u => u.Id == user.Id)).Email
        );
        using var revoked = await second.GetAsync("/me");
        Assert.Equal(HttpStatusCode.Unauthorized, revoked.StatusCode);
    }

    [Fact]
    public async Task EmailVerificationCannotClaimAnAddressLinkedAfterTheCodeWasIssued()
    {
        await using var host = await CreateTestAppAsync();
        using var client = host.App.CreateClient();
        const string email = "claimed@example.org";
        using var issued = await client.PostAsJsonAsync("/auth/request-login-code", new { email });
        Assert.Equal(HttpStatusCode.NoContent, issued.StatusCode);
        await using var scope = host.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        db.Users.Add(new UserEntity { Username = "Linked", Email = email });
        await db.SaveChangesAsync();

        using var response = await client.PostAsJsonAsync(
            "/auth/login-with-code",
            new { email, code = host.Mail.GetCode(email) }
        );
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
    }

    [Fact]
    public async Task PasswordRecoveryRequiresFreshEmailProofAndRevokesOtherSessions()
    {
        var clock = new ManualTimeProvider(DateTimeOffset.UtcNow);
        await using var host = await CreateTestAppAsync(clock: clock);
        using var first = host.App.CreateClient();
        using var second = host.App.CreateClient();
        const string email = "recover@example.org";
        const string original = "Initial password 123";
        using var requested = await first.PostAsJsonAsync(
            "/auth/request-login-code",
            new { email }
        );
        Assert.Equal(HttpStatusCode.NoContent, requested.StatusCode);
        using var login = await first.PostAsJsonAsync(
            "/auth/login-with-code",
            new { email, code = host.Mail.GetCode(email) }
        );
        Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
        using var weak = await first.PostAsJsonAsync(
            "/me/password",
            new { newPassword = "123456789012345" }
        );
        Assert.Equal(HttpStatusCode.BadRequest, weak.StatusCode);
        using var setup = await first.PostAsJsonAsync(
            "/me/password",
            new { newPassword = original }
        );
        Assert.Equal(HttpStatusCode.NoContent, setup.StatusCode);
        using var byPassword = await second.PostAsJsonAsync(
            "/auth/login",
            new { email, password = original }
        );
        Assert.Equal(HttpStatusCode.NoContent, byPassword.StatusCode);
        var replacement = new { newPassword = "A better third password" };
        using var denied = await second.PostAsJsonAsync("/me/password", replacement);
        Assert.Equal(HttpStatusCode.BadRequest, denied.StatusCode);

        await using var scope = host.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        await db.Cooldowns.Where(c => c.Key == $"email_code_request:{email}").ExecuteDeleteAsync();
        using var resend = await first.PostAsJsonAsync("/auth/request-login-code", new { email });
        Assert.Equal(HttpStatusCode.NoContent, resend.StatusCode);
        using var proof = await first.PostAsJsonAsync(
            "/auth/login-with-code",
            new { email, code = host.Mail.GetCode(email) }
        );
        Assert.Equal(HttpStatusCode.NoContent, proof.StatusCode);
        var session = await first.GetFromJsonAsync<JsonElement>("/me");
        Assert.True(session.GetProperty("canRecoverPassword").GetBoolean());
        await db.Cooldowns.Where(c => c.Key == $"email_code_request:{email}").ExecuteDeleteAsync();
        using var pending = await second.PostAsJsonAsync("/auth/request-login-code", new { email });
        Assert.Equal(HttpStatusCode.NoContent, pending.StatusCode);
        using var reset = await first.PostAsJsonAsync("/me/password", replacement);
        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);
        var rotated = await first.GetFromJsonAsync<JsonElement>("/me");
        Assert.False(rotated.GetProperty("canRecoverPassword").GetBoolean());
        using var discarded = await second.PostAsJsonAsync(
            "/auth/login-with-code",
            new { email, code = host.Mail.GetCode(email) }
        );
        Assert.Equal(HttpStatusCode.BadRequest, discarded.StatusCode);
        using var repeated = await first.PostAsJsonAsync("/me/password", replacement);
        Assert.Equal(HttpStatusCode.BadRequest, repeated.StatusCode);
        using var expired = await second.GetAsync("/me");
        Assert.Equal(HttpStatusCode.Unauthorized, expired.StatusCode);
        clock.Advance(TimeSpan.FromMinutes(16));
        using var stale = await first.PostAsJsonAsync(
            "/me/email",
            new { newEmail = "other@example.org" }
        );
        Assert.Equal(HttpStatusCode.Forbidden, stale.StatusCode);
        using var link = await first.PostAsync("/me/connections/vk", null);
        Assert.Equal(HttpStatusCode.Forbidden, link.StatusCode);
    }

    [Fact]
    public async Task EmailCodeLoginRejectsAddressRemovedByConcurrentChange()
    {
        await using var host = await CreateTestAppAsync();
        using var client = host.App.CreateClient();
        const string email = "before-change@example.org";
        await using var seed = host.App.Services.CreateAsyncScope();
        await seed
            .ServiceProvider.GetRequiredService<UserRegistrationService>()
            .CreateVisitorAsync(email, CancellationToken.None);
        using var issued = await client.PostAsJsonAsync("/auth/request-login-code", new { email });
        Assert.Equal(HttpStatusCode.NoContent, issued.StatusCode);

        await using var scope = host.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        await using var change = await db.Database.BeginTransactionAsync();
        var user = await db.Users.SingleAsync(u => u.Email == email);
        user.Email = "after-change@example.org";
        await db.SaveChangesAsync();

        var login = client.PostAsJsonAsync(
            "/auth/login-with-code",
            new { email, code = host.Mail.GetCode(email) }
        );
        // Wait until PostgreSQL confirms the login is blocked by this uncommitted change.
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (
            !login.IsCompleted
            && !await db
                .Database.SqlQueryRaw<bool>(
                    """
                    SELECT EXISTS (
                        SELECT FROM pg_locks WHERE NOT granted AND pg_backend_pid() = ANY(pg_blocking_pids(pid))
                    ) AS "Value"
                    """
                )
                .SingleAsync(timeout.Token)
        )
        {
            await Task.Delay(10, timeout.Token);
        }

        await change.CommitAsync();
        using var response = await login;
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(ErrorCodes.InvalidOtpCode, problem.GetProperty("code").GetString());
        Assert.False(response.Headers.Contains("Set-Cookie"));
        Assert.False(await db.AuthSessions.AnyAsync(s => s.UserId == user.Id));
    }

    [Fact]
    public async Task CleanupDeletesOnlyCodesExpiringAtOrBeforeTheCutoff()
    {
        var cutoff = new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);
        var clock = new ManualTimeProvider(cutoff);
        await using var host = await CreateTestAppAsync(clock: clock);
        await using var scope = host.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync();

        static AuthCodeEntity Code(string subject, DateTimeOffset expiresAt) =>
            new()
            {
                Purpose = "cleanup-test",
                Subject = subject,
                CodeHash = "synthetic",
                Value = "synthetic",
                ExpiresAt = expiresAt,
            };

        db.AuthCodes.AddRange(
            Code("expired", cutoff.AddSeconds(-1)),
            Code("at-cutoff", cutoff),
            Code("usable", cutoff.AddSeconds(1))
        );
        await db.SaveChangesAsync();

        await RemoveExpiredCodesHandler.Handle(
            new RemoveExpiredCodes(),
            db,
            clock,
            CancellationToken.None
        );

        var remaining = await db
            .AuthCodes.Where(code => code.Purpose == "cleanup-test")
            .Select(code => code.Subject)
            .ToListAsync();
        Assert.Equal(["usable"], remaining);
    }
}
