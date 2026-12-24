using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text.Json;
using FanFan.Api.Common;
using FanFan.Api.Data;
using FanFan.Api.Integrations.Push;
using FanFan.Api.Integrations.Telegram;
using FanFan.Api.Integrations.Vk;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace FanFan.Tests;

public sealed partial class NotificationTests(PostgresFixture database)
{
    private static readonly string[] NotificationsSendPermissions = [Permissions.NotificationsSend];
    private static readonly string[] ScheduleAndQuestPermissions =
    [
        Permissions.ScheduleManage,
        Permissions.ScheduleSetup,
        Permissions.QuestAward,
    ];
    private static readonly string[] VisitorRoles = ["visitor"];
    private static readonly string[] VolunteerAndOrganizerRoles = ["volunteer", "organizer"];
    private static readonly string[] OrganizerAndVolunteerRoles = ["organizer", "volunteer"];
    private static readonly string[] VolunteerRoles = ["volunteer"];

    private sealed class FakeTelegramClient : ITelegramBotClient
    {
        public ConcurrentQueue<(long ChatId, string Text)> Sent { get; } = new();

        public Func<long, Exception?>? Fault { get; set; }

        public Task SendMessageAsync(
            long chatId,
            string text,
            object replyMarkup,
            CancellationToken ct
        )
        {
            if (Fault?.Invoke(chatId) is { } ex)
            {
                throw ex;
            }

            Sent.Enqueue((chatId, text));
            return Task.CompletedTask;
        }
    }

    private sealed class FakeVkClient : IVkCommunityClient
    {
        public ConcurrentQueue<(long PeerId, string Message)> Sent { get; } = new();

        public ConcurrentQueue<long> Deleted { get; } = new();

        public bool AllowMessages { get; set; } = true;

        public Func<long, Exception?>? Fault { get; set; }

        public Task<bool> IsMessagesFromGroupAllowedAsync(long userId, CancellationToken ct) =>
            Task.FromResult(AllowMessages);

        public Task<long> SendMessageAsync(
            long peerId,
            string message,
            int randomId,
            object keyboard,
            CancellationToken ct
        )
        {
            if (Fault?.Invoke(peerId) is { } ex)
            {
                throw ex;
            }

            Sent.Enqueue((peerId, message));
            return Task.FromResult(12345L);
        }

        public Task DeleteMessageAsync(long messageId, CancellationToken ct)
        {
            Deleted.Enqueue(messageId);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeWebPushClient : IWebPushClient
    {
        public ConcurrentQueue<(string Endpoint, string Urgency, string? Topic)> Sent { get; } =
            new();

        public Func<string, WebPushResult>? Handler { get; set; }

        public void EnsureAvailable() { }

        public Task<WebPushResult> SendAsync(
            WebPushSubscriptionData subscription,
            object messageData,
            int ttlSeconds,
            string urgency,
            string? topic,
            CancellationToken ct
        )
        {
            Sent.Enqueue((subscription.Endpoint, urgency, topic));
            var result = Handler?.Invoke(subscription.Endpoint)
                ?? new WebPushResult(StatusCodes.Status201Created, null);
            return Task.FromResult(result);
        }
    }

    private static WebApplicationFactory<Program> CreateApp(
        WebApplicationFactory<Program> root,
        FakeTelegramClient? telegram = null,
        FakeVkClient? vk = null,
        FakeWebPushClient? push = null
    ) =>
        root.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<ITelegramBotClient>();
                services.RemoveAll<IVkCommunityClient>();
                services.RemoveAll<IWebPushClient>();
                services.AddSingleton<ITelegramBotClient>(telegram ?? new FakeTelegramClient());
                services.AddSingleton<IVkCommunityClient>(vk ?? new FakeVkClient());
                services.AddSingleton<IWebPushClient>(push ?? new FakeWebPushClient());
            })
        );

    private static async Task<(
        HttpClient Client,
        Guid UserId,
        int Number,
        string Username
    )> SignInAsync(
        WebApplicationFactory<Program> app,
        string role = "visitor",
        bool receiveAnnouncements = false,
        long? telegramId = null,
        long? vkId = null,
        bool? receiveTelegram = null,
        bool? receiveVk = null,
        params string[] permissions
    )
    {
        var client = app.CreateClient();
        var token = Guid.NewGuid().ToString("N");
        var username = "n" + token[..10];
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        var user = new UserEntity
        {
            Username = username,
            Role = role,
            ReceiveAllAnnouncements = receiveAnnouncements,
            ReceiveTelegramNotifications = receiveTelegram ?? telegramId.HasValue,
            ReceiveVkNotifications = receiveVk ?? vkId.HasValue,
        };
        foreach (var permission in permissions)
        {
            user.Permissions.Add(new UserPermissionEntity { Permission = permission });
        }

        if (telegramId is { } tg)
        {
            user.SocialIdentities.Add(
                new SocialIdentityEntity
                {
                    Provider = "telegram",
                    Subject = tg.ToString(CultureInfo.InvariantCulture),
                    ProviderUserId = tg,
                }
            );
        }

        if (vkId is { } vkUser)
        {
            user.SocialIdentities.Add(
                new SocialIdentityEntity
                {
                    Provider = "vk",
                    Subject = vkUser.ToString(CultureInfo.InvariantCulture),
                    ProviderUserId = vkUser,
                }
            );
        }

        db.Users.Add(user);
        await TestUser.SignInAsync(db, client, user, token);
        return (client, user.Id, user.Number, username);
    }

    private static async Task ExpectErrorAsync(
        HttpResponseMessage response,
        HttpStatusCode status,
        string code
    )
    {
        using (response)
        {
            Assert.Equal(status, response.StatusCode);
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(code, body.GetProperty("code").GetString());
        }
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> condition, int timeoutMs = 10000)
    {
        var deadline = DateTimeOffset.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTimeOffset.UtcNow < deadline)
        {
            if (await condition())
            {
                return;
            }

            await Task.Delay(50);
        }

        Assert.Fail("Condition did not become true before timeout.");
    }
}
