using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FanFan.Api.Common;
using FanFan.Api.Configuration;
using FanFan.Api.Data;
using FanFan.Api.Features.Auth;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;
using Xunit;

namespace FanFan.Tests;

public sealed class AccountTests
{
    private sealed class Mail : ICodeDelivery
    {
        public string Code { get; private set; } = "";
        public Task SendAsync(string email, string code, bool confirmation, CancellationToken cancellationToken)
        {
            Code = code;
            return Task.CompletedTask;
        }
    }

    private sealed class Providers : ISocialProviders
    {
        public Task<SocialIdentity> ExchangeAsync(OAuthFlow flow, string code, string device, CancellationToken ct) =>
            Task.FromResult(new SocialIdentity { Provider = flow.Provider, Subject = "subject", ProviderId = 123 });
    }

    [Fact]
    public async Task BrowserAccountLifecycle()
    {
        await using var container = new PostgreSqlBuilder(SettingsTests.DatabaseImage).Build();
        await container.StartAsync();
        var mail = new Mail();
        await using var root = new WebApplicationFactory<Program>();
        await using var app = root.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.PostConfigure<DatabaseOptions>(options =>
            {
                options.Host = container.Hostname;
                options.Port = container.GetMappedPublicPort(5432);
                options.User = "postgres";
                options.Name = "postgres";
                options.Password = "postgres";
            });
            services.PostConfigure<FanFanOptions>(options =>
            {
                options.Web.EnabledOAuthProviders = ["vk", "telegram"];
                options.Bot.ClientId = options.Bot.ClientSecret = "test";
                options.Vk.ClientId = options.Vk.ClientSecret = "test";
            });
            services.AddSingleton<ICodeDelivery>(mail);
            services.AddSingleton<ISocialProviders, Providers>();
        }));
        using var browser = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        var user = new Account
        {
            Username = "Лиса",
            Email = "legacy@example.org",
            PasswordHash = "$argon2id$v=19$m=65536,t=3,p=4$fgTJHSlluVCiye4+Ga07qw$0VgYTbl1vGOFCsHIsWgLnHXCKTnoCrk9R0dZsgo417Q",
            Permissions = ["settings:manage"]
        };
        var originalHash = user.PasswordHash;
        db.Add(user);
        await db.SaveChangesAsync();
        using var wrong = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["email"] = user.Email,
            ["password"] = "IncorrectPassword"
        });
        using var rejectedLogin = await browser.PostAsync("/auth/login", wrong);
        Assert.Equal(HttpStatusCode.Unauthorized, rejectedLogin.StatusCode);
        Assert.False(rejectedLogin.Headers.Contains("Set-Cookie"));
        await db.Entry(user).ReloadAsync();
        Assert.Equal(originalHash, user.PasswordHash);

        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["email"] = " Legacy@Example.org ",
            ["password"] = "SyntheticPassword"
        });
        using var login = await browser.PostAsync("/auth/login", form);
        Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
        var cookie = login.Headers.GetValues("Set-Cookie").Single().Split(';')[0];
        await using (var authenticatedScope = app.Services.CreateAsyncScope())
        {
            var identity = authenticatedScope.ServiceProvider.GetRequiredService<CurrentUserProvider>();
            var context = new DefaultHttpContext();
            context.Request.Headers.Cookie = cookie;
            var account = await authenticatedScope.ServiceProvider.GetRequiredService<Sessions>().ReadAsync(context);
            Assert.Equal(user.Id, identity.Id);
            Assert.Equal(user.Id, identity.RequireId());
            Assert.Same(account, identity.RequireUser());
            var anonymousIdentity = scope.ServiceProvider.GetRequiredService<CurrentUserProvider>();
            Assert.Null(anonymousIdentity.Id);
            Assert.Null(anonymousIdentity.User);
            var error = Assert.Throws<AuthenticationAppException>(() => anonymousIdentity.RequireId());
            Assert.Equal(ErrorCodes.UserNotAuthenticated, error.Code);
            Assert.Throws<AuthenticationAppException>(() => anonymousIdentity.RequireUser());
        }

        await db.Entry(user).ReloadAsync();
        Assert.Equal(originalHash, user.PasswordHash);
        using var foreign = new HttpRequestMessage(HttpMethod.Post, "/auth/logout");
        foreign.Headers.Add("Origin", "https://example.org");
        using var blocked = await browser.SendAsync(foreign);
        Assert.Equal(HttpStatusCode.Forbidden, blocked.StatusCode);
        var profile = await browser.GetFromJsonAsync<JsonElement>("/me");
        Assert.Equal(user.Id, profile.GetProperty("id").GetGuid());
        using var allowed = await browser.GetAsync("/settings");
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        browser.DefaultRequestHeaders.Add("X-Expected-User-Id", Guid.NewGuid().ToString());
        using var denied = await browser.PatchAsJsonAsync("/me", new { username = "Миша" });
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        browser.DefaultRequestHeaders.Remove("X-Expected-User-Id");
        using var invalid = await browser.PatchAsJsonAsync("/me", new { username = "!?" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, invalid.StatusCode);
        using var update = await browser.PatchAsJsonAsync("/me", new { username = "Миша" });
        Assert.Equal(HttpStatusCode.NoContent, update.StatusCode);
        using var start = await browser.GetAsync("/me/connections/vk");
        var state = QueryHelpers.ParseQuery(start.Headers.Location!.Query)["state"];
        using var logout = await browser.PostAsync("/auth/logout", null);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        using var replay = app.CreateClient();
        replay.DefaultRequestHeaders.Add("Cookie", cookie);
        using var rejected = await replay.GetAsync("/me");
        Assert.Equal(HttpStatusCode.Unauthorized, rejected.StatusCode);
        using var failed = await browser.GetAsync($"/auth/oauth/vk/callback?state={state}&code=test");
        Assert.Equal("/profile/account?oauthLinkError=session_changed", failed.Headers.Location?.OriginalString);
        using var anonymous = await browser.GetAsync("/me");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        const string email = "new@example.org";
        using var request = await browser.PostAsJsonAsync("/auth/request-login-code", new { email });
        Assert.Equal(HttpStatusCode.NoContent, request.StatusCode);
        using var cooldown = await browser.PostAsJsonAsync("/auth/request-login-code", new { email });
        Assert.Equal(HttpStatusCode.TooManyRequests, cooldown.StatusCode);
        using var verified = await browser.PostAsJsonAsync("/auth/login-with-code", new { email, code = mail.Code });
        Assert.Equal(HttpStatusCode.NoContent, verified.StatusCode);
        using var reused = await browser.PostAsJsonAsync("/auth/login-with-code", new { email, code = mail.Code });
        Assert.Equal(HttpStatusCode.BadRequest, reused.StatusCode);
        using var forbidden = await browser.GetAsync("/settings");
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        using var password = await browser.PostAsJsonAsync("/me/password", new { old_password = (string?)null, new_password = "SyntheticPassword" });
        Assert.Equal(HttpStatusCode.NoContent, password.StatusCode);
        var passwordHash = await db.Set<Account>().Where(a => a.Email == email).Select(a => a.PasswordHash).SingleAsync();
        Assert.StartsWith("$argon2id$", passwordHash, StringComparison.Ordinal);
        using var second = app.CreateClient();
        using var credentials = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["email"] = email,
            ["password"] = "SyntheticPassword"
        });
        using var signedIn = await second.PostAsync("/auth/login", credentials);
        Assert.Equal(HttpStatusCode.NoContent, signedIn.StatusCode);
        using var changed = await browser.PostAsJsonAsync("/me/password",
            new { old_password = "SyntheticPassword", new_password = "UpdatedPassword" });
        Assert.Equal(HttpStatusCode.NoContent, changed.StatusCode);
        var changedHash = await db.Set<Account>().Where(a => a.Email == email).Select(a => a.PasswordHash).SingleAsync();
        Assert.StartsWith("$argon2id$", changedHash, StringComparison.Ordinal);
        Assert.NotEqual(passwordHash, changedHash);
        Assert.True(Sodium.PasswordHash.ArgonHashStringVerify(changedHash!, "UpdatedPassword"));
        using var revoked = await second.GetAsync("/me");
        Assert.Equal(HttpStatusCode.Unauthorized, revoked.StatusCode);
        using var change = await browser.PostAsJsonAsync("/me/email", new { new_email = "changed@example.org" });
        Assert.Equal(HttpStatusCode.NoContent, change.StatusCode);
        using var confirm = await browser.PostAsJsonAsync("/auth/confirm-email-code", new { code = mail.Code });
        Assert.Equal(HttpStatusCode.NoContent, confirm.StatusCode);
        using var prefs = await browser.PatchAsJsonAsync("/me/settings", new { receive_all_announcements = false });
        Assert.Equal(HttpStatusCode.NoContent, prefs.StatusCode);
        using var enable = await browser.PatchAsJsonAsync("/me/settings", new { receive_vk_notifications = true });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, enable.StatusCode);
        var updated = await browser.GetFromJsonAsync<JsonElement>("/me");
        Assert.Equal("changed@example.org", updated.GetProperty("email").GetString());
        Assert.False(updated.GetProperty("settings").GetProperty("receive_all_announcements").GetBoolean());
        foreach (var provider in new[] { "telegram", "vk" })
        {
            using var link = await browser.GetAsync($"/me/connections/{provider}");
            var nonce = QueryHelpers.ParseQuery(link.Headers.Location!.Query)["state"];
            using var callback = await browser.GetAsync($"/auth/oauth/{provider}/callback?state={nonce}&code=test");
            Assert.Equal("/profile/account", callback.Headers.Location?.OriginalString);
            using var social = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
            using var begin = await social.GetAsync($"/auth/oauth/{provider}/start?next=//example.org");
            var loginState = QueryHelpers.ParseQuery(begin.Headers.Location!.Query)["state"];
            using var finish = await social.GetAsync($"/auth/oauth/{provider}/callback?state={loginState}&code=test");
            Assert.Equal("/", finish.Headers.Location?.OriginalString);
            var linked = await social.GetFromJsonAsync<JsonElement>("/me");
            Assert.Equal(updated.GetProperty("id").GetGuid(), linked.GetProperty("id").GetGuid());
            using var unlink = await browser.DeleteAsync($"/me/connections/{provider}");
            Assert.Equal(HttpStatusCode.NoContent, unlink.StatusCode);
        }
    }
}
