using System.Net;
using System.Text.Json;
using FanFan.Api.Common;
using FanFan.Api.Data;
using FanFan.Api.Integrations.Messaging;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FanFan.Tests;

public sealed partial class NotificationTests
{
    [Fact]
    public async Task PushSubscriptionCrudEnforcesOwnership()
    {
        await using var root = await database.CreateAppAsync();
        await using var app = CreateApp(root);
        var (alice, _, _, _) = await SignInAsync(app);
        var (bob, _, _, _) = await SignInAsync(app);
        var endpoint = $"https://push.example/device/{Guid.NewGuid():N}";

        await ExpectErrorAsync(
            await alice.PostAsJsonAsync(
                "/push-subscriptions",
                new
                {
                    endpoint = "http://127.0.0.1:8080/internal",
                    p256dh = "BExampleKey",
                    auth = "AuthKey",
                }
            ),
            HttpStatusCode.BadRequest,
            ErrorCodes.ValidationError
        );

        var create = await alice.PostAsJsonAsync(
            "/push-subscriptions",
            new
            {
                endpoint,
                p256dh = "BExampleKey",
                auth = "AuthKey",
            }
        );
        Assert.Equal(HttpStatusCode.NoContent, create.StatusCode);

        await ExpectErrorAsync(
            await alice.PostAsJsonAsync(
                "/push-subscriptions",
                new
                {
                    endpoint,
                    p256dh = "BExampleKey",
                    auth = "AuthKey",
                }
            ),
            HttpStatusCode.Conflict,
            ErrorCodes.PushSubscriptionAlreadyExists
        );

        var aliceLookup = await (
            await alice.PostAsJsonAsync("/push-subscriptions/lookup", new { endpoint })
        ).Content.ReadFromJsonAsync<JsonElement>();
        var bobLookup = await (
            await bob.PostAsJsonAsync("/push-subscriptions/lookup", new { endpoint })
        ).Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(aliceLookup.GetProperty("subscribed").GetBoolean());
        Assert.False(bobLookup.GetProperty("subscribed").GetBoolean());

        await ExpectErrorAsync(
            await bob.PostAsJsonAsync("/push-subscriptions/remove", new { endpoint }),
            HttpStatusCode.Forbidden,
            ErrorCodes.AccessDenied
        );

        var remove = await alice.PostAsJsonAsync("/push-subscriptions/remove", new { endpoint });
        Assert.Equal(HttpStatusCode.NoContent, remove.StatusCode);

        await ExpectErrorAsync(
            await alice.PostAsJsonAsync("/push-subscriptions/remove", new { endpoint }),
            HttpStatusCode.NotFound,
            ErrorCodes.PushSubscriptionNotFound
        );
    }

    [Fact]
    public async Task MessengerActivationValidatesLinkStatusAndCooldown()
    {
        await using var root = await database.CreateAppAsync();
        var telegram = new FakeTelegramClient();
        var vk = new FakeVkClient();
        await using var app = CreateApp(root, telegram: telegram, vk: vk);

        var (unlinked, _, _, _) = await SignInAsync(app);
        await ExpectErrorAsync(
            await unlinked.PostAsync("/me/connections/vk/notifications", null),
            HttpStatusCode.NotFound,
            ErrorCodes.SocialAccountNotLinked
        );
        await ExpectErrorAsync(
            await unlinked.PostAsync("/me/connections/telegram/notifications", null),
            HttpStatusCode.NotFound,
            ErrorCodes.SocialAccountNotLinked
        );

        var (vkDeniedUser, vkDeniedId, _, _) = await SignInAsync(
            app,
            vkId: 880001,
            receiveVk: false
        );
        vk.AllowMessages = false;
        await ExpectErrorAsync(
            await vkDeniedUser.PostAsync("/me/connections/vk/notifications", null),
            HttpStatusCode.Conflict,
            ErrorCodes.VkMessagesNotAllowed
        );
        await ExpectErrorAsync(
            await vkDeniedUser.PostAsync("/me/connections/vk/notifications", null),
            HttpStatusCode.TooManyRequests,
            ErrorCodes.NotificationsCheckTooFast
        );

        var (vkOkUser, vkOkId, _, _) = await SignInAsync(app, vkId: 880002, receiveVk: false);
        vk.AllowMessages = true;
        Assert.Equal(
            HttpStatusCode.NoContent,
            (await vkOkUser.PostAsync("/me/connections/vk/notifications", null)).StatusCode
        );

        var (tgBlockedUser, tgBlockedId, _, _) = await SignInAsync(
            app,
            telegramId: 880003,
            receiveTelegram: false
        );
        telegram.Fault = id => id == 880003 ? new UserRevokedChannelException() : null;
        await ExpectErrorAsync(
            await tgBlockedUser.PostAsync("/me/connections/telegram/notifications", null),
            HttpStatusCode.Conflict,
            ErrorCodes.TelegramBotBlocked
        );
        await ExpectErrorAsync(
            await tgBlockedUser.PostAsync("/me/connections/telegram/notifications", null),
            HttpStatusCode.TooManyRequests,
            ErrorCodes.NotificationsCheckTooFast
        );

        var (tgOkUser, tgOkId, _, _) = await SignInAsync(
            app,
            telegramId: 880004,
            receiveTelegram: false
        );
        Assert.Equal(
            HttpStatusCode.NoContent,
            (await tgOkUser.PostAsync("/me/connections/telegram/notifications", null)).StatusCode
        );

        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        Assert.True((await db.Users.FindAsync(vkOkId))!.ReceiveVkNotifications);
        Assert.False((await db.Users.FindAsync(vkDeniedId))!.ReceiveVkNotifications);
        Assert.False((await db.Users.FindAsync(tgBlockedId))!.ReceiveTelegramNotifications);
        Assert.True((await db.Users.FindAsync(tgOkId))!.ReceiveTelegramNotifications);
    }

    [Fact]
    public async Task UnexpectedTelegramFailureAllowsImmediateActivationRetry()
    {
        await using var root = await database.CreateAppAsync();
        var telegram = new FakeTelegramClient
        {
            Fault = _ => new InvalidOperationException("Provider failure"),
        };
        await using var app = CreateApp(root, telegram: telegram);
        var (client, _, _, _) = await SignInAsync(app, telegramId: 880005, receiveTelegram: false);
        const string path = "/me/connections/telegram/notifications";
        Assert.Equal(
            HttpStatusCode.InternalServerError,
            (await client.PostAsync(path, null)).StatusCode
        );
        telegram.Fault = null;
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync(path, null)).StatusCode);
    }

    [Fact]
    public async Task TelegramThrottlingReturnsProviderDelayAndRetainsCooldown()
    {
        await using var root = await database.CreateAppAsync();
        var telegram = new FakeTelegramClient
        {
            Fault = _ => new NotificationRetryAfterException(75),
        };
        await using var app = CreateApp(root, telegram: telegram);
        var (client, _, _, _) = await SignInAsync(app, telegramId: 880006, receiveTelegram: false);
        const string path = "/me/connections/telegram/notifications";
        using var response = await client.PostAsync(path, null);
        Assert.Equal(TimeSpan.FromSeconds(75), response.Headers.RetryAfter?.Delta);
        await ExpectErrorAsync(
            response,
            HttpStatusCode.TooManyRequests,
            ErrorCodes.NotificationsCheckTooFast
        );
        telegram.Fault = null;
        await ExpectErrorAsync(
            await client.PostAsync(path, null),
            HttpStatusCode.TooManyRequests,
            ErrorCodes.NotificationsCheckTooFast
        );
    }
}
