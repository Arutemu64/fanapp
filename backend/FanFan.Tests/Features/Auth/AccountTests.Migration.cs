using System.Net;
using System.Text.Json;
using FanFan.Api.Common;
using FanFan.Api.Common.Identity;
using FanFan.Api.Data;
using FanFan.Api.Features.Auth;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FanFan.Tests;

public sealed partial class AccountTests
{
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

        Assert.False(await db.Users.AnyAsync(u => u.Number == 0 || u.Number == 1));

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
}
