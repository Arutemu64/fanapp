using System.Net;
using System.Text.Json;
using FanFan.Api.Common;
using FanFan.Api.Features.Users;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Xunit;

namespace FanFan.Tests;

public sealed partial class AccountTests
{
    [Fact]
    public async Task TelegramLoginRejectsExternalRedirectAndUnlinkRequiresAnotherSignInMethod()
    {
        await using var host = await CreateTestAppAsync(enabledProviders: ["telegram"]);
        using var client = host.App.CreateClient(
            new WebApplicationFactoryClientOptions { AllowAutoRedirect = false }
        );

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
    }
}
