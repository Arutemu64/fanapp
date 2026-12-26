using System.Net;
using System.Text.Json;
using FanFan.Api.Common;
using FanFan.Api.Data;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FanFan.Tests;

public sealed partial class AccountTests
{
    [Fact]
    public async Task ProfilePatchRejectsTrailingNewlinesAndAllowsOmittedFields()
    {
        await using var host = await CreateTestAppAsync();
        using var client = host.App.CreateClient();
        await using var scope = host.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        var user = new UserEntity { Username = "Alice" };
        db.Users.Add(user);
        await TestUser.SignInAsync(db, client, user, Guid.NewGuid().ToString("N"));

        foreach (var (field, value) in new[] { ("username", "Alice\n"), ("avatarSeed", "abcd\n") })
        {
            using var invalid = await client.PatchAsJsonAsync(
                "/me",
                new Dictionary<string, string>(StringComparer.Ordinal) { [field] = value }
            );
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
            var problem = await invalid.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(ErrorCodes.ValidationError, problem.GetProperty("code").GetString());
            Assert.True(problem.GetProperty("errors").TryGetProperty(field, out _));
        }

        using var valid = await client.PatchAsJsonAsync("/me", new { avatarSeed = "abcd" });
        Assert.Equal(HttpStatusCode.NoContent, valid.StatusCode);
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
    public async Task LoginRejectsFormDataAndInvalidEmail()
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
    }
}
