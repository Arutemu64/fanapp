using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FanFan.Api.Cli;
using FanFan.Api.Common;
using FanFan.Api.Common.Identity;
using FanFan.Api.Configuration;
using FanFan.Api.Data;
using FanFan.Api.Features.Auth;
using FanFan.Api.Features.Realtime;
using FanFan.Api.Features.Users;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Polly.CircuitBreaker;
using Polly.Timeout;
using Testcontainers.PostgreSql;
using Xunit;

namespace FanFan.Tests;

public sealed class AccountTests(PostgresFixture database)
{
    private const string TestRemoteIpHeader = "X-Test-Remote-Ip";
    private const string SyntheticArgon2IdHash =
        "$argon2id$v=19$m=65536,t=3,p=4$fgTJHSlluVCiye4+Ga07qw$0VgYTbl1vGOFCsHIsWgLnHXCKTnoCrk9R0dZsgo417Q";

    private sealed class CapturingMailDelivery : ICodeDelivery
    {
        private readonly ConcurrentDictionary<string, string> _codesByEmail = new(
            StringComparer.OrdinalIgnoreCase
        );

        public bool FailNext { get; set; }

        public string? LastUsername { get; private set; }

        public Task SendAsync(
            string email,
            string? username,
            string code,
            bool confirmation,
            CancellationToken cancellationToken
        )
        {
            if (FailNext)
            {
                FailNext = false;
                throw new UpstreamServiceException(ErrorCodes.EmailDeliveryFailed);
            }

            LastUsername = username;
            _codesByEmail[email] = code;
            return Task.CompletedTask;
        }

        public string GetCode(string email) => _codesByEmail[email];
    }

    private sealed class ConfigurableSocialProviders : ISocialProviders
    {
        public Exception? Failure { get; set; }

        public string Subject { get; set; } = "subject-default";

        public long ProviderUserId { get; set; } = 12345;

        public Task<VerifiedSocialIdentity> ExchangeAsync(
            OAuthFlow flow,
            string code,
            string deviceId,
            CancellationToken cancellationToken
        ) =>
            Failure is { } failure
                ? Task.FromException<VerifiedSocialIdentity>(failure)
                : Task.FromResult(
                    new VerifiedSocialIdentity(flow.Provider, Subject, ProviderUserId)
                );
    }

    private sealed class SimulatedRemoteIpStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
        {
            return app =>
            {
                app.Use(
                    (context, middlewareNext) =>
                    {
                        if (
                            context.Request.Headers.TryGetValue(TestRemoteIpHeader, out var rawIp)
                            && IPAddress.TryParse(rawIp.ToString(), out var parsedIp)
                        )
                        {
                            context.Connection.RemoteIpAddress = parsedIp;
                        }

                        return middlewareNext(context);
                    }
                );
                next(app);
            };
        }
    }

    [Fact]
    public async Task DeniedAccessCoversEveryProtectedEndpointAndOfflineMismatch()
    {
        await using var host = await CreateTestAppAsync();
        using var anonymous = host.App.CreateClient(
            new WebApplicationFactoryClientOptions { AllowAutoRedirect = false }
        );

        (HttpMethod Method, string Path, HttpContent? Body)[] protectedRoutes =
        [
            (HttpMethod.Get, "/me", null),
            (HttpMethod.Patch, "/me", JsonContent.Create(new { username = "Алиса" })),
            (HttpMethod.Get, "/me/username-suggestion", null),
            (
                HttpMethod.Patch,
                "/me/settings",
                JsonContent.Create(new { receiveAllAnnouncements = true })
            ),
            (
                HttpMethod.Post,
                "/me/password",
                JsonContent.Create(
                    new { oldPassword = (string?)null, newPassword = "ValidPassword123" }
                )
            ),
            (
                HttpMethod.Post,
                "/me/email",
                JsonContent.Create(new { newEmail = "anon@example.org" })
            ),
            (HttpMethod.Post, "/me/email/confirm", JsonContent.Create(new { code = "123456" })),
            (HttpMethod.Post, "/me/connections/telegram", null),
            (HttpMethod.Delete, "/me/connections/telegram", null),
            (HttpMethod.Post, "/me/connections/telegram/notifications", null),
            (HttpMethod.Post, "/me/connections/vk/notifications", null),
        ];

        foreach (var (method, path, body) in protectedRoutes)
        {
            using var request = new HttpRequestMessage(method, path) { Content = body };
            using var response = await anonymous.SendAsync(request);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(ErrorCodes.UserNotAuthenticated, problem.GetProperty("code").GetString());
        }

        // Sign in a visitor without settings:manage and verify 403 on /settings and X-Expected-User-Id mismatch.
        using var signedIn = host.App.CreateClient(
            new WebApplicationFactoryClientOptions { AllowAutoRedirect = false }
        );
        const string visitorEmail = "denied-check@example.org";
        using var codeReq = await signedIn.PostAsJsonAsync(
            "/auth/request-login-code",
            new { email = visitorEmail }
        );
        Assert.Equal(HttpStatusCode.NoContent, codeReq.StatusCode);
        using var codeLogin = await signedIn.PostAsJsonAsync(
            "/auth/login-with-code",
            new { email = visitorEmail, code = host.Mail.GetCode(visitorEmail) }
        );
        Assert.Equal(HttpStatusCode.NoContent, codeLogin.StatusCode);

        using var settingsForbidden = await signedIn.GetAsync("/settings");
        Assert.Equal(HttpStatusCode.Forbidden, settingsForbidden.StatusCode);
        var forbiddenBody = await settingsForbidden.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(ErrorCodes.AccessDenied, forbiddenBody.GetProperty("code").GetString());

        using var mismatchReq = new HttpRequestMessage(HttpMethod.Patch, "/me")
        {
            Content = JsonContent.Create(new { username = "Михаил" }),
        };
        mismatchReq.Headers.Add(ExpectedUserIdMiddleware.HeaderName, Guid.NewGuid().ToString());
        using var mismatchRes = await signedIn.SendAsync(mismatchReq);
        Assert.Equal(HttpStatusCode.Forbidden, mismatchRes.StatusCode);
    }

    [Fact]
    public async Task SyntheticTransferredRowsPreserveArgon2IdHashesUuidsAndRequireEmailForPasswordSetup()
    {
        var socialProviders = new ConfigurableSocialProviders
        {
            Subject = "tg-transferred-sub",
            ProviderUserId = 987654321,
        };
        await using var host = await CreateTestAppAsync(socialProviders: socialProviders);
        using var browser = host.App.CreateClient(
            new WebApplicationFactoryClientOptions { AllowAutoRedirect = false }
        );

        await using var scope = host.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();

        // Verify system accounts and festengine-bot permission were seeded by migration.
        Assert.True(
            await db.Users.AnyAsync(u => u.Id == UserEntity.SystemUserId && u.Username == "system")
        );
        Assert.True(
            await db.Users.AnyAsync(u =>
                u.Id == UserEntity.StageConsoleUserId && u.Username == "festengine-bot"
            )
        );
        Assert.True(
            await db.UserPermissions.AnyAsync(p =>
                p.UserId == UserEntity.StageConsoleUserId
                && p.Permission == Permissions.ScheduleManage
            )
        );

        // Simulate DBeaver table-to-table copy from Python backup (users -> Users, socialIdentities -> SocialIdentities, user_permissions -> UserPermissions).
        var importedPasswordUserId = Guid.CreateVersion7();
        var importedSocialOnlyUserId = Guid.CreateVersion7();
        var importedSocialRowId = Guid.CreateVersion7();
        var importedPermRowId = Guid.CreateVersion7();

        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO "Users" ("Id", "Username", "HashedPassword", "Email", "AvatarSeed", "Number",
                "ReceiveAllAnnouncements", "ReceiveTelegramNotifications", "ReceiveVkNotifications", "Role")
            VALUES
                ({importedPasswordUserId}, 'ЛисаИмпорт', {SyntheticArgon2IdHash}, 'legacy@example.org', 'seed1234', 424242,
                    false, true, false, 'volunteer'),
                ({importedSocialOnlyUserId}, 'ТелеграмГость', NULL, NULL, 'seed5678', 535353,
                    false, true, false, 'visitor')
            """
        );

        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO "UserPermissions" ("Id", "UserId", "Permission")
            VALUES ({importedPermRowId}, {importedPasswordUserId}, 'settings:manage')
            """
        );

        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO "SocialIdentities" ("Id", "UserId", "Provider", "Subject", "ProviderUserId")
            VALUES ({importedSocialRowId}, {importedSocialOnlyUserId}, 'telegram', 'tg-transferred-sub', 111222333)
            """
        );

        browser.DefaultRequestHeaders.Add(TestRemoteIpHeader, "203.0.113.91");
        // 1. Wrong password leaves imported Argon2id hash untouched.
        using var wrongForm = JsonContent.Create(
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["email"] = "legacy@example.org",
                ["password"] = "IncorrectPassword",
            }
        );
        using var rejected = await browser.PostAsync("/auth/login", wrongForm);
        Assert.Equal(HttpStatusCode.Unauthorized, rejected.StatusCode);
        Assert.False(rejected.Headers.Contains("Set-Cookie"));
        var hashAfterFailure = await db
            .Users.AsNoTracking()
            .Where(u => u.Id == importedPasswordUserId)
            .Select(u => u.HashedPassword)
            .SingleAsync();
        Assert.Equal(SyntheticArgon2IdHash, hashAfterFailure);

        // 2. Correct password authenticates, preserves UUID & Argon2id hash byte-for-byte, and honors transferred permission.
        using var rightForm = JsonContent.Create(
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["email"] = " Legacy@Example.org ",
                ["password"] = "SyntheticPassword",
            }
        );
        using var loggedIn = await browser.PostAsync("/auth/login", rightForm);
        Assert.Equal(HttpStatusCode.NoContent, loggedIn.StatusCode);
        var cookieHeader = loggedIn.Headers.GetValues("Set-Cookie").Single().Split(';')[0];

        Assert.Equal(
            2,
            (await db.RateLimits.SingleAsync(r => r.Key == "login:ip:203.0.113.91")).Hits
        );
        var hashAfterSuccess = await db
            .Users.AsNoTracking()
            .Where(u => u.Id == importedPasswordUserId)
            .Select(u => u.HashedPassword)
            .SingleAsync();
        Assert.Equal(SyntheticArgon2IdHash, hashAfterSuccess);

        var me = await browser.GetFromJsonAsync<JsonElement>("/me");
        Assert.Equal(importedPasswordUserId, me.GetProperty("id").GetGuid());
        Assert.Equal(424242, me.GetProperty("number").GetInt32());
        Assert.Equal("volunteer", me.GetProperty("role").GetString());
        Assert.Contains(
            me.GetProperty("permissions").EnumerateArray().Select(e => e.GetString()),
            p => p == "settings:manage"
        );

        using var settingsOk = await browser.GetAsync("/settings");
        Assert.Equal(HttpStatusCode.OK, settingsOk.StatusCode);

        // Verify CurrentUserProvider reuses the authenticated entity in DI scope.
        await using (var authScope = host.App.Services.CreateAsyncScope())
        {
            var identity = authScope.ServiceProvider.GetRequiredService<CurrentUserProvider>();
            var httpContext = new DefaultHttpContext();
            httpContext.Request.Headers.Cookie = cookieHeader;
            var sessions = authScope.ServiceProvider.GetRequiredService<SessionService>();
            var userEntity = await sessions.AuthenticateAsync(httpContext, CancellationToken.None);
            Assert.NotNull(userEntity);
            Assert.Equal(importedPasswordUserId, identity.RequireId());
            Assert.Same(userEntity, identity.RequireUser());
            await using var otherScope = host.App.Services.CreateAsyncScope();
            Assert.Null(otherScope.ServiceProvider.GetRequiredService<CurrentUserProvider>().User);
            Assert.Null(
                await sessions.AuthenticateAsync(new DefaultHttpContext(), CancellationToken.None)
            );
            Assert.Null(identity.User);
            Assert.Throws<AuthenticationAppException>(() => identity.RequireId());
        }

        // Social login resolves the transferred provider subject to the original UUID.
        using var socialClient = host.App.CreateClient(
            new WebApplicationFactoryClientOptions { AllowAutoRedirect = false }
        );
        using var startSocial = await socialClient.GetAsync("/auth/oauth/telegram/start");
        Assert.Equal(HttpStatusCode.Redirect, startSocial.StatusCode);
        var state = QueryHelpers
            .ParseQuery(startSocial.Headers.Location!.Query)["state"]
            .ToString();

        using var finishSocial = await socialClient.GetAsync(
            $"/auth/oauth/telegram/callback?state={state}&code=ok"
        );
        Assert.Equal(HttpStatusCode.SeeOther, finishSocial.StatusCode);

        var socialProfile = await socialClient.GetFromJsonAsync<JsonElement>("/me");
        Assert.Equal(importedSocialOnlyUserId, socialProfile.GetProperty("id").GetGuid());
        Assert.Equal(JsonValueKind.Null, socialProfile.GetProperty("email").ValueKind);
        Assert.False(socialProfile.GetProperty("hasPassword").GetBoolean());

        // ProviderUserId was refreshed to 987654321 during login.
        var refreshedProviderUserId = await db
            .SocialIdentities.AsNoTracking()
            .Where(s => s.Id == importedSocialRowId)
            .Select(s => s.ProviderUserId)
            .SingleAsync();
        Assert.Equal(987654321L, refreshedProviderUserId);

        using var noEmail = await socialClient.PostAsJsonAsync(
            "/me/password",
            new { newPassword = "SocialOnlyPassword1!" }
        );
        Assert.Equal(HttpStatusCode.BadRequest, noEmail.StatusCode);
        Assert.Equal(
            ErrorCodes.UserHasNoEmail,
            (await noEmail.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()
        );
        const string address = "linked@example.org";
        using var request = await socialClient.PostAsJsonAsync(
            "/me/email",
            new { newEmail = address }
        );
        Assert.Equal(HttpStatusCode.NoContent, request.StatusCode);
        using var confirmation = await socialClient.PostAsJsonAsync(
            "/me/email/confirm",
            new { code = host.Mail.GetCode(address) }
        );
        Assert.Equal(HttpStatusCode.NoContent, confirmation.StatusCode);
        using var setPw = await socialClient.PostAsJsonAsync(
            "/me/password",
            new { oldPassword = (string?)null, newPassword = "SocialOnlyPassword1!" }
        );
        Assert.Equal(HttpStatusCode.NoContent, setPw.StatusCode);

        var socialHash = await db
            .Users.AsNoTracking()
            .Where(u => u.Id == importedSocialOnlyUserId)
            .Select(u => u.HashedPassword)
            .SingleAsync();
        Assert.StartsWith("$argon2id$", socialHash, StringComparison.Ordinal);

        // A second request authenticates before the first commits its password change.
        await using var staleScope = host.App.Services.CreateAsyncScope();
        var staleRequest = new DefaultHttpContext();
        staleRequest.Request.Headers.Cookie = setPw
            .Headers.GetValues("Set-Cookie")
            .Single()
            .Split(';')[0];
        var staleSessions = staleScope.ServiceProvider.GetRequiredService<SessionService>();
        Assert.NotNull(await staleSessions.AuthenticateAsync(staleRequest, CancellationToken.None));

        using var changePw = await socialClient.PostAsJsonAsync(
            "/me/password",
            new { oldPassword = "SocialOnlyPassword1!", newPassword = "SocialOnlyPassword2!" }
        );
        Assert.Equal(HttpStatusCode.NoContent, changePw.StatusCode);
        Assert.Equal(
            1,
            await db.AuthSessions.CountAsync(s => s.UserId == importedSocialOnlyUserId)
        );

        var stalePasswords = staleScope.ServiceProvider.GetRequiredService<PasswordAuthService>();
        var staleInput = new ChangePasswordRequest
        {
            OldPassword = "SocialOnlyPassword1!",
            NewPassword = "OtherPassword123!",
        };
        var error = await Assert.ThrowsAsync<ConstraintViolationException>(() =>
            stalePasswords.ChangePasswordAsync(staleInput, CancellationToken.None)
        );
        Assert.Equal(ErrorCodes.IncorrectPassword, error.Code);

        for (var attempt = 1; attempt < 5; attempt++)
        {
            using var failed = await socialClient.PostAsJsonAsync(
                "/me/password",
                new { oldPassword = "wrong", newPassword = "OtherPassword123!" }
            );
            Assert.Equal(HttpStatusCode.BadRequest, failed.StatusCode);
        }

        using var blocked = await socialClient.PostAsJsonAsync(
            "/me/password",
            new { oldPassword = "SocialOnlyPassword2!", newPassword = "OtherPassword123!" }
        );
        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
        Assert.NotNull(blocked.Headers.RetryAfter);
    }

    [Fact]
    public async Task AltchaHmacChallengeVerifiesOnceAndRejectsReplayOrTampering()
    {
        var testHmacKey = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");
        await using var host = await CreateTestAppAsync(altchaHmacKey: testHmacKey);
        using var client = host.App.CreateClient();

        await using var scope = host.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        var cooldownsBefore = await db.Cooldowns.CountAsync();

        // Issuing a challenge is stateless and writes zero DB rows.
        var dto = await client.GetFromJsonAsync<JsonElement>("/auth/captcha-challenge");
        Assert.Equal(cooldownsBefore, await db.Cooldowns.CountAsync());

        var challenge = dto.GetProperty("challenge");
        var parameters = challenge.GetProperty("parameters");
        // The previous issuer signed these eight fields in ordinal order.
        var fields = parameters
            .EnumerateObject()
            .OrderBy(field => field.Name, StringComparer.Ordinal)
            .ToDictionary(field => field.Name, field => field.Value, StringComparer.Ordinal);
        Assert.Equal(8, fields.Count);
        var secret = Convert.ToHexStringLower(
            HMACSHA256.HashData(Encoding.UTF8.GetBytes(testHmacKey), "challenge-signature"u8)
        );
        var signature = HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(secret),
            JsonSerializer.SerializeToUtf8Bytes(fields)
        );
        Assert.Equal(
            Convert.ToHexStringLower(signature),
            challenge.GetProperty("signature").GetString()
        );
        var solvedToken = SolveAltchaChallenge(challenge, parameters);
        var captcha = scope.ServiceProvider.GetRequiredService<CaptchaService>();
        var tampered = Encoding
            .UTF8.GetString(Convert.FromBase64String(solvedToken))
            .Replace("\"cost\":5000", "\"cost\":1", StringComparison.Ordinal);
        var invalidToken = Convert.ToBase64String(Encoding.UTF8.GetBytes(tampered));
        Assert.NotEqual(solvedToken, invalidToken, StringComparer.Ordinal);
        await Assert.ThrowsAsync<AccessDeniedException>(() =>
            captcha.VerifyAsync(invalidToken, CancellationToken.None)
        );

        // Missing or tampered token fails with 403 CAPTCHA_VERIFICATION_FAILED.
        using var missingRes = await client.PostAsJsonAsync(
            "/auth/request-login-code",
            new { email = "altcha@example.org", captchaToken = (string?)null }
        );
        Assert.Equal(HttpStatusCode.Forbidden, missingRes.StatusCode);
        var missingProblem = await missingRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(
            ErrorCodes.CaptchaVerificationFailed,
            missingProblem.GetProperty("code").GetString()
        );

        // Solved token succeeds once.
        using var validRes = await client.PostAsJsonAsync(
            "/auth/request-login-code",
            new { email = "altcha@example.org", captchaToken = solvedToken }
        );
        Assert.Equal(HttpStatusCode.NoContent, validRes.StatusCode);

        // Replaying the exact same solved token fails with 403 CAPTCHA_VERIFICATION_FAILED.
        using var replayRes = await client.PostAsJsonAsync(
            "/auth/request-login-code",
            new { email = "altcha-second@example.org", captchaToken = solvedToken }
        );
        Assert.Equal(HttpStatusCode.Forbidden, replayRes.StatusCode);
        var replayProblem = await replayRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(
            ErrorCodes.CaptchaVerificationFailed,
            replayProblem.GetProperty("code").GetString()
        );
    }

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
    public async Task TrustedForwardedHeadersIsolateBrowsersAndIgnoreUntrustedSpoofing()
    {
        await using var host = await CreateTestAppAsync();
        using var client = host.App.CreateClient();

        // Browser 1 behind loopback proxy exhausts its 20-request IP allowance on /auth/request-login-code.
        for (var i = 0; i < 20; i++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, "/auth/request-login-code")
            {
                Content = JsonContent.Create(new { email = $"browser1-{i}@example.org" }),
            };
            req.Headers.Add(TestRemoteIpHeader, "127.0.0.1");
            req.Headers.Add("X-Forwarded-For", "198.51.100.10");
            using var res = await client.SendAsync(req);
            Assert.Equal(HttpStatusCode.NoContent, res.StatusCode);
        }

        using (
            var blockedReq = new HttpRequestMessage(HttpMethod.Post, "/auth/request-login-code")
            {
                Content = JsonContent.Create(new { email = "browser1-blocked@example.org" }),
            }
        )
        {
            blockedReq.Headers.Add(TestRemoteIpHeader, "127.0.0.1");
            blockedReq.Headers.Add("X-Forwarded-For", "198.51.100.10");
            using var blockedRes = await client.SendAsync(blockedReq);
            Assert.Equal(HttpStatusCode.TooManyRequests, blockedRes.StatusCode);
            var body = await blockedRes.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(ErrorCodes.TooManyLoginCodeRequests, body.GetProperty("code").GetString());
        }

        // Browser 2 behind the same loopback proxy has a distinct X-Forwarded-For and is unaffected!
        using (
            var browser2Req = new HttpRequestMessage(HttpMethod.Post, "/auth/request-login-code")
            {
                Content = JsonContent.Create(new { email = "browser2-ok@example.org" }),
            }
        )
        {
            browser2Req.Headers.Add(TestRemoteIpHeader, "127.0.0.1");
            browser2Req.Headers.Add("X-Forwarded-For", "198.51.100.20");
            using var browser2Res = await client.SendAsync(browser2Req);
            Assert.Equal(HttpStatusCode.NoContent, browser2Res.StatusCode);
        }

        // Untrusted peer (203.0.113.50) rotating spoofed X-Forwarded-For headers still shares its socket IP bucket.
        for (var i = 0; i < 20; i++)
        {
            using var spoofReq = new HttpRequestMessage(HttpMethod.Post, "/auth/request-login-code")
            {
                Content = JsonContent.Create(new { email = $"spoof-{i}@example.org" }),
            };
            spoofReq.Headers.Add(TestRemoteIpHeader, "203.0.113.50");
            spoofReq.Headers.Add("X-Forwarded-For", $"192.0.2.{i + 1}");
            using var spoofRes = await client.SendAsync(spoofReq);
            Assert.Equal(HttpStatusCode.NoContent, spoofRes.StatusCode);
        }

        using var spoofBlockedReq = new HttpRequestMessage(
            HttpMethod.Post,
            "/auth/request-login-code"
        )
        {
            Content = JsonContent.Create(new { email = "spoof-blocked@example.org" }),
        };
        spoofBlockedReq.Headers.Add(TestRemoteIpHeader, "203.0.113.50");
        spoofBlockedReq.Headers.Add("X-Forwarded-For", "192.0.2.250");
        using var spoofBlockedRes = await client.SendAsync(spoofBlockedReq);
        Assert.Equal(HttpStatusCode.TooManyRequests, spoofBlockedRes.StatusCode);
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
    public async Task LinkingRequiresTheOriginalSessionEvenWhenTheUserSignsInAgain()
    {
        await using var host = await CreateTestAppAsync();
        using var client = host.App.CreateClient(
            new WebApplicationFactoryClientOptions { AllowAutoRedirect = false }
        );

        async Task SignInAsync()
        {
            using var start = await client.GetAsync("/auth/oauth/telegram/start");
            var state = QueryHelpers.ParseQuery(start.Headers.Location!.Query)["state"];
            using var finish = await client.GetAsync(
                $"/auth/oauth/telegram/callback?state={state}&code=ok"
            );
            Assert.Equal(HttpStatusCode.SeeOther, finish.StatusCode);
        }
        async Task<string> StartAsync()
        {
            using var start = await client.PostAsync("/me/connections/vk", null);
            var url = (
                await start.Content.ReadFromJsonAsync<AccountLinkResponse>()
            )!.AuthorizationUrl;
            var state = QueryHelpers.ParseQuery(url.Query)["state"];
            return $"/auth/oauth/vk/callback?state={state}&code=ok&device_id=test";
        }

        await SignInAsync();
        var callback = await StartAsync();
        await SignInAsync();
        using var mismatch = await client.GetAsync(callback);
        Assert.Equal(
            "/profile/account?oauthLinkError=session_changed",
            mismatch.Headers.Location?.OriginalString
        );
        var before = await client.GetFromJsonAsync<JsonElement>("/me");
        Assert.Single(before.GetProperty("socialIdentities").EnumerateArray());
        using var success = await client.GetAsync(await StartAsync());
        Assert.Equal("/profile/account", success.Headers.Location?.OriginalString);
        var after = await client.GetFromJsonAsync<JsonElement>("/me");
        var methods = after.GetProperty("socialIdentities");
        Assert.Equal(2, methods.GetArrayLength());
        Assert.All(methods.EnumerateArray(), method =>
            Assert.True(method.GetProperty("canUnlink").GetBoolean())
        );
        await using var scope = host.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        Assert.Single(await db.AuthSessions.ToListAsync());
    }

    [Fact]
    public async Task DisabledProviderCannotBeTheLastRemainingSignInMethod()
    {
        await using var host = await CreateTestAppAsync(enabledProviders: ["telegram"]);
        using var client = host.App.CreateClient();
        await using var scope = host.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        var user = new UserEntity { Username = "Visitor" };
        foreach (var provider in new[] { "telegram", "vk" })
        {
            user.SocialIdentities.Add(
                new SocialIdentityEntity
                {
                    Provider = provider,
                    Subject = "test",
                    ProviderUserId = 42,
                }
            );
        }
        db.Users.Add(user);
        await TestUser.SignInAsync(db, client, user, Guid.NewGuid().ToString("N"));
        var me = await client.GetFromJsonAsync<JsonElement>("/me");
        var telegram = me.GetProperty("socialIdentities")
            .EnumerateArray()
            .Single(m => m.GetProperty("provider").GetString() == "telegram");
        Assert.False(telegram.GetProperty("canUnlink").GetBoolean());
        using var denied = await client.DeleteAsync("/me/connections/telegram");
        Assert.Equal(HttpStatusCode.Conflict, denied.StatusCode);
    }

    [Fact]
    public async Task BrowserWritesRequireClientHeaderEvenWithoutOrigin()
    {
        await using var host = await CreateTestAppAsync();
        using var client = host.App.CreateClient();
        client.DefaultRequestHeaders.Remove("X-FanFan-Client");
        using var response = await client.PostAsync("/auth/logout", null);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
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

        // Advance clock to within 3 hours of the 30-day expiry (<= 6h touch threshold).
        clock.Advance(TimeSpan.FromDays(30) - TimeSpan.FromHours(3));

        // 1. Normal request renews session expiry and writes a single renewed Set-Cookie.
        using var meRes = await client.GetAsync("/me");
        Assert.Equal(HttpStatusCode.OK, meRes.StatusCode);
        Assert.Single(meRes.Headers.GetValues("Set-Cookie"));

        // Advance again to within 2 hours of the renewed 30-day expiry.
        clock.Advance(TimeSpan.FromDays(30) - TimeSpan.FromHours(2));

        // 2. Logout on a near-expiry session emits Clear-Site-Data and a single deletion Set-Cookie (never duplicate renewal + deletion).
        using var logoutRes = await client.PostAsync("/auth/logout", null);
        Assert.Equal(HttpStatusCode.NoContent, logoutRes.StatusCode);
        Assert.Equal("\"cookies\"", logoutRes.Headers.GetValues("Clear-Site-Data").Single());
        Assert.Single(logoutRes.Headers.GetValues("Set-Cookie"));

        // 3. Replaying the revoked cookie returns 401 (never 500).
        using var replayClient = host.App.CreateClient();
        replayClient.DefaultRequestHeaders.Add("Cookie", cookiePair);
        using var replayRes = await replayClient.GetAsync("/me");
        Assert.Equal(HttpStatusCode.Unauthorized, replayRes.StatusCode);

        // Confirm session row was removed.
        await using var scope = host.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        Assert.False(await db.AuthSessions.AnyAsync(s => s.TokenHash == tokenHash));
    }

    [Fact]
    public async Task PublicConfigListsEnabledLoginProvidersInDisplayOrder()
    {
        await using var host = await CreateTestAppAsync(
            enabledProviders: ["telegram", "vk", "telegram"]
        );
        using var client = host.App.CreateClient();
        var config = await client.GetFromJsonAsync<JsonElement>("/config");
        var providers = config.GetProperty("deployment").GetProperty("socialProviders");
        Assert.Equal(
            ["telegram", "vk"],
            providers.EnumerateArray().Select(p => p.GetString()),
            StringComparer.Ordinal
        );
        var legacy = await client.GetFromJsonAsync<JsonElement>("/auth/oauth/providers");
        Assert.True(JsonElement.DeepEquals(providers, legacy.GetProperty("providers")));
    }

    [Theory]
    [InlineData(false, "/login?oauthLoginError=failed&next=%2Fschedule")]
    [InlineData(true, "/profile/account?oauthLinkError=failed")]
    public async Task ProviderOutageRedirectsOAuthCallback(bool link, string expected)
    {
        var provider = new ConfigurableSocialProviders { Subject = "outage-test" };
        await using var host = await CreateTestAppAsync(socialProviders: provider);
        using var client = host.App.CreateClient(
            new WebApplicationFactoryClientOptions { AllowAutoRedirect = false }
        );

        if (link)
        {
            using var login = await client.GetAsync("/auth/oauth/telegram/start");
            var loginState = QueryHelpers.ParseQuery(login.Headers.Location!.Query)["state"];
            using var signedIn = await client.GetAsync(
                $"/auth/oauth/telegram/callback?state={loginState}&code=ok"
            );
            Assert.Equal(HttpStatusCode.SeeOther, signedIn.StatusCode);
        }

        provider.Failure = link ? new BrokenCircuitException() : new TimeoutRejectedException();
        using var start = link
            ? await client.PostAsync("/me/connections/vk", null)
            : await client.GetAsync("/auth/oauth/vk/start?next=%2Fschedule");
        var url = link
            ? (await start.Content.ReadFromJsonAsync<AccountLinkResponse>())!.AuthorizationUrl
            : start.Headers.Location!;
        var query = QueryHelpers.ParseQuery(url.Query);
        Assert.Equal("vkid.personal_info", query["scope"].ToString());
        var state = query["state"];
        using var finish = await client.GetAsync(
            $"/auth/oauth/vk/callback?state={state}&code=ok&device_id=test"
        );
        Assert.Equal(HttpStatusCode.SeeOther, finish.StatusCode);
        Assert.Equal(expected, finish.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task FailedIdentityInsertRollsBackNewSocialUser()
    {
        var provider = new ConfigurableSocialProviders { Subject = "rejected-subject" };
        await using var host = await CreateTestAppAsync(socialProviders: provider);
        using var client = host.App.CreateClient(
            new WebApplicationFactoryClientOptions { AllowAutoRedirect = false }
        );
        await using var scope = host.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        await db.Database.ExecuteSqlRawAsync(
            """
            ALTER TABLE "SocialIdentities" ADD CONSTRAINT reject_test_subject
            CHECK ("Subject" <> 'rejected-subject')
            """
        );
        var before = await db.Users.CountAsync();
        using var start = await client.GetAsync("/auth/oauth/telegram/start");
        var state = QueryHelpers.ParseQuery(start.Headers.Location!.Query)["state"].ToString();
        using var finish = await client.GetAsync(
            $"/auth/oauth/telegram/callback?state={state}&code=ok"
        );
        Assert.Equal("/login?oauthLoginError=failed", finish.Headers.Location?.OriginalString);
        Assert.Equal(before, await db.Users.CountAsync());
    }

    [Fact]
    public async Task ProfileValidationUnlinkIdempotencyOAuthRedirectsAndOperatorCliConformToSpec()
    {
        await using var host = await CreateTestAppAsync(enabledProviders: ["telegram"]);
        using var client = host.App.CreateClient(
            new WebApplicationFactoryClientOptions { AllowAutoRedirect = false }
        );

        using var legacy = new FormUrlEncodedContent([
            new KeyValuePair<string, string>("email", "a@b.co"),
        ]);
        using var oldLogin = await client.PostAsync("/auth/login", legacy);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, oldLogin.StatusCode);

        using var badForm = JsonContent.Create(
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["email"] = "not-an-email",
                ["password"] = "ValidPassword123",
            }
        );
        using var badFormRes = await client.PostAsync("/auth/login", badForm);
        Assert.Equal(HttpStatusCode.BadRequest, badFormRes.StatusCode);
        var badFormProblem = await badFormRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(badFormProblem.GetProperty("errors").TryGetProperty("email", out _));

        // 2. Unknown {provider} returns 400; disabled provider preserves sanitized ?next= path.
        using var unknownProvider = await client.GetAsync("/auth/oauth/github/start");
        Assert.Equal(HttpStatusCode.BadRequest, unknownProvider.StatusCode);

        using var disabledProvider = await client.GetAsync("/auth/oauth/vk/start?next=%2Fschedule");
        Assert.Equal(HttpStatusCode.SeeOther, disabledProvider.StatusCode);
        Assert.Equal(
            "/login?oauthLoginError=failed&next=%2Fschedule",
            disabledProvider.Headers.Location?.OriginalString
        );

        // 3. Sign in via Telegram OAuth (social-only account, no email) and verify friendly username, unlink guards & idempotency.
        using var tgStart = await client.GetAsync("/auth/oauth/telegram/start?next=//evil.example");
        var tgState = QueryHelpers.ParseQuery(tgStart.Headers.Location!.Query)["state"].ToString();
        using var tgFinish = await client.GetAsync(
            $"/auth/oauth/telegram/callback?state={tgState}&code=ok"
        );
        Assert.Equal("/", tgFinish.Headers.Location?.OriginalString);

        var suggestion = await client.GetFromJsonAsync<JsonElement>("/me/username-suggestion");
        var suggestedName = suggestion.GetProperty("username").GetString()!;
        Assert.True(UsernameCatalog.IsValidFormat(suggestedName));
        Assert.DoesNotContain("_", suggestedName, StringComparison.Ordinal);

        // Cannot remove last sign-in method when email is null and only 1 social identity is linked.
        using var lastMethodRes = await client.DeleteAsync("/me/connections/telegram");
        Assert.Equal(HttpStatusCode.Conflict, lastMethodRes.StatusCode);
        var lastMethodProblem = await lastMethodRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(
            ErrorCodes.CannotRemoveLastSignInMethod,
            lastMethodProblem.GetProperty("code").GetString()
        );

        // Unlinking an unlinked provider (vk) is an idempotent 204 no-op!
        using var idempotentUnlink = await client.DeleteAsync("/me/connections/vk");
        Assert.Equal(HttpStatusCode.NoContent, idempotentUnlink.StatusCode);

        // Messenger notification stub returns 404 when unlinked and 409 when linked.
        using var vkNotifNotLinked = await client.PostAsync(
            "/me/connections/vk/notifications",
            null
        );
        Assert.Equal(HttpStatusCode.NotFound, vkNotifNotLinked.StatusCode);
        using var tgNotifBlocked = await client.PostAsync(
            "/me/connections/telegram/notifications",
            null
        );
        Assert.Equal(HttpStatusCode.Conflict, tgNotifBlocked.StatusCode);

        // Structured 400 on PATCH /me/settings when enabling telegram/vk notifications.
        using var enableVkPatch = await client.PatchAsJsonAsync(
            "/me/settings",
            new { receiveVkNotifications = true }
        );
        Assert.Equal(HttpStatusCode.BadRequest, enableVkPatch.StatusCode);
        var patchProblem = await enableVkPatch.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(
            patchProblem.GetProperty("errors").TryGetProperty("receiveVkNotifications", out _)
        );

        // Add email so Telegram can be unlinked, and verify unlinking preserves ReceiveTelegramNotifications flag.
        using var addEmail = await client.PostAsJsonAsync(
            "/me/email",
            new { newEmail = "social-linked@example.org" }
        );
        Assert.Equal(HttpStatusCode.NoContent, addEmail.StatusCode);
        using var confirmEmail = await client.PostAsJsonAsync(
            "/me/email/confirm",
            new { code = host.Mail.GetCode("social-linked@example.org") }
        );
        Assert.Equal(HttpStatusCode.NoContent, confirmEmail.StatusCode);

        using var unlinkTg = await client.DeleteAsync("/me/connections/telegram");
        Assert.Equal(HttpStatusCode.NoContent, unlinkTg.StatusCode);
        using var unlinkTgAgain = await client.DeleteAsync("/me/connections/telegram");
        Assert.Equal(HttpStatusCode.NoContent, unlinkTgAgain.StatusCode);

        var afterUnlink = await client.GetFromJsonAsync<JsonElement>("/me");
        Assert.True(
            afterUnlink
                .GetProperty("settings")
                .GetProperty("receiveTelegramNotifications")
                .GetBoolean()
        );

        // 4. Operator CLI: users create (default organizer role, no auto-wildcard) + permissions grant/list/revoke.
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var password = RandomNumberGenerator.GetHexString(32);
        var createExit = await OperatorCli.RunAsync(
            host.App.Services,
            ["users", "create", "ОргКли", "Organizer@Example.org"],
            input: new StringReader(password + "\n"),
            output: stdout,
            error: stderr
        );
        Assert.Equal(0, createExit);

        using var organizer = host.App.CreateClient();
        using var loginForm = JsonContent.Create(
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["email"] = "organizer@example.org",
                ["password"] = password,
            }
        );
        using var foreignLogin = new HttpRequestMessage(HttpMethod.Post, "/auth/login")
        {
            Content = loginForm,
        };
        foreignLogin.Headers.Add("Origin", "https://untrusted.example");
        using var denied = await organizer.SendAsync(foreignLogin);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Assert.False(denied.Headers.Contains("Set-Cookie"));

        using var login = await organizer.PostAsJsonAsync(
            "/auth/login",
            new { email = "organizer@example.org", password }
        );
        Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
        var profile = await organizer.GetFromJsonAsync<JsonElement>("/me");
        Assert.Equal("ОргКли", profile.GetProperty("username").GetString());

        var listEmptyOut = new StringWriter();
        Assert.Equal(
            0,
            await OperatorCli.RunAsync(
                host.App.Services,
                ["permissions", "list", "ОргКли"],
                output: listEmptyOut,
                error: stderr
            )
        );
        Assert.Contains("has no permissions", listEmptyOut.ToString(), StringComparison.Ordinal);

        Assert.Equal(
            0,
            await OperatorCli.RunAsync(
                host.App.Services,
                ["permissions", "grant", "ОргКли", "*"],
                output: stdout,
                error: stderr
            )
        );
        Assert.Equal(
            0,
            await OperatorCli.RunAsync(
                host.App.Services,
                ["permissions", "grant", "ОргКли", "*"],
                output: stdout,
                error: stderr
            )
        );

        var listGrantedOut = new StringWriter();
        Assert.Equal(
            0,
            await OperatorCli.RunAsync(
                host.App.Services,
                ["permissions", "list", "ОргКли"],
                output: listGrantedOut,
                error: stderr
            )
        );
        Assert.Equal("*", listGrantedOut.ToString().Trim());

        Assert.Equal(
            0,
            await OperatorCli.RunAsync(
                host.App.Services,
                ["permissions", "revoke", "ОргКли", "*"],
                output: stdout,
                error: stderr
            )
        );
        Assert.Equal(
            0,
            await OperatorCli.RunAsync(
                host.App.Services,
                ["permissions", "revoke", "ОргКли", "*"],
                output: stdout,
                error: stderr
            )
        );
    }

    private static string SolveAltchaChallenge(JsonElement challenge, JsonElement parameters)
    {
        var nonceBytes = Convert.FromHexString(parameters.GetProperty("nonce").GetString()!);
        var saltBytes = Convert.FromHexString(parameters.GetProperty("salt").GetString()!);
        var cost = parameters.GetProperty("cost").GetInt32();
        var keyLength = parameters.GetProperty("keyLength").GetInt32();
        var keyPrefix = parameters.GetProperty("keyPrefix").GetString()!;

        Span<byte> password = stackalloc byte[20];
        nonceBytes.CopyTo(password);

        for (uint counter = 0; counter <= 5000; counter++)
        {
            BinaryPrimitives.WriteUInt32BigEndian(password[16..], counter);
            var derived = Rfc2898DeriveBytes.Pbkdf2(
                password,
                saltBytes,
                cost,
                HashAlgorithmName.SHA256,
                keyLength
            );
            var derivedHex = Convert.ToHexStringLower(derived);
            if (derivedHex.StartsWith(keyPrefix, StringComparison.OrdinalIgnoreCase))
            {
                var tokenJson = JsonSerializer.Serialize(
                    new
                    {
                        challenge,
                        solution = new
                        {
                            counter,
                            derivedKey = derivedHex,
                            time = 1,
                        },
                    }
                );
                return Convert.ToBase64String(Encoding.UTF8.GetBytes(tokenJson));
            }
        }

        throw new InvalidOperationException(
            "Failed to solve test ALTCHA challenge within expected counter range."
        );
    }

    private async Task<TestHostBundle> CreateTestAppAsync(
        string? altchaHmacKey = null,
        string[]? enabledProviders = null,
        ConfigurableSocialProviders? socialProviders = null,
        TimeProvider? clock = null
    )
    {
        var mail = new CapturingMailDelivery();
        var providers = socialProviders ?? new ConfigurableSocialProviders();
        var root = await database.CreateAppAsync();
        var app = root.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
            {
                services.AddTransient<IStartupFilter, SimulatedRemoteIpStartupFilter>();
                services.PostConfigure<FanFanOptions>(options =>
                {
                    options.Web.EnabledOAuthProviders =
                    [
                        .. (enabledProviders ?? ["vk", "telegram"]),
                    ];
                    options.Bot.ClientId = "test-bot-id";
                    options.Bot.ClientSecret = "test-bot-secret";
                    options.Vk.ClientId = "test-vk-id";
                    options.Vk.ClientSecret = "test-vk-secret";
                    options.Altcha.HmacKey = altchaHmacKey ?? string.Empty;
                });
                services.AddSingleton<ICodeDelivery>(mail);
                services.AddSingleton<ISocialProviders>(providers);
                if (clock is not null)
                {
                    services.AddSingleton(clock);
                }
            })
        );

        return new TestHostBundle(root, app, mail);
    }

    private sealed class TestHostBundle(
        WebApplicationFactory<Program> root,
        WebApplicationFactory<Program> app,
        CapturingMailDelivery mail
    ) : IAsyncDisposable
    {
        public WebApplicationFactory<Program> App { get; } = app;

        public CapturingMailDelivery Mail { get; } = mail;

        public async ValueTask DisposeAsync()
        {
            await App.DisposeAsync();
            await root.DisposeAsync();
        }
    }
}
