using System.Net;
using System.Text.Json;
using FanFan.Api.Data;
using FanFan.Api.Features.Auth;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Polly.CircuitBreaker;
using Polly.Timeout;
using Xunit;

namespace FanFan.Tests;

public sealed partial class AccountTests
{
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
    public async Task UnknownAndDisabledProvidersReturnDistinctErrors()
    {
        await using var host = await CreateTestAppAsync(enabledProviders: ["telegram"]);
        using var client = host.App.CreateClient(
            new WebApplicationFactoryClientOptions { AllowAutoRedirect = false }
        );

        using var unknownProvider = await client.GetAsync("/auth/oauth/github/start");
        Assert.Equal(HttpStatusCode.BadRequest, unknownProvider.StatusCode);

        using var disabledProvider = await client.GetAsync("/auth/oauth/vk/start?next=%2Fschedule");
        Assert.Equal(HttpStatusCode.SeeOther, disabledProvider.StatusCode);
        Assert.Equal(
            "/login?oauthLoginError=failed&next=%2Fschedule",
            disabledProvider.Headers.Location?.OriginalString
        );
    }
}
