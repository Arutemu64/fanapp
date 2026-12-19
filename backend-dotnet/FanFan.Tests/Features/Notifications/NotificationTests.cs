using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FanFan.Api.Common;
using FanFan.Api.Configuration;
using FanFan.Api.Data;
using FanFan.Api.Features.Auth;
using FanFan.Api.Features.Notifications;
using FanFan.Api.Features.Quest;
using FanFan.Api.Features.Realtime;
using FanFan.Api.Features.Schedule;
using FanFan.Api.Integrations.Messaging;
using FanFan.Api.Integrations.Push;
using FanFan.Api.Integrations.Telegram;
using FanFan.Api.Integrations.Vk;
using FanFan.Api.Jobs;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace FanFan.Tests;

public sealed class NotificationTests(PostgresFixture database) : IClassFixture<PostgresFixture>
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

    [Fact]
    public async Task FeedPaginationUnreadCountAndMarkReadAreUserScoped()
    {
        await using var root = new FanFanWebApplicationFactory(database);
        await using var app = CreateApp(root);
        var (alice, aliceId, _, _) = await SignInAsync(app);
        var (bob, bobId, _, _) = await SignInAsync(app);
        using var anonymous = app.CreateClient();

        await ExpectErrorAsync(
            await anonymous.GetAsync("/notifications"),
            HttpStatusCode.Unauthorized,
            ErrorCodes.UserNotAuthenticated
        );

        var baseTime = DateTimeOffset.UtcNow.AddMinutes(-10);
        var aliceIds = new[]
        {
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
        };
        var bobNotifId = Guid.CreateVersion7();
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
            for (var i = 0; i < aliceIds.Length; i++)
            {
                db.Notifications.Add(
                    new NotificationEntity
                    {
                        Id = aliceIds[i],
                        UserId = aliceId,
                        Title = $"T{i}",
                        Body = $"B{i}",
                        Type = NotificationType.Default,
                        CreatedAt = baseTime.AddSeconds(i),
                        UpdatedAt = baseTime.AddSeconds(i),
                    }
                );
            }

            db.Notifications.Add(
                new NotificationEntity
                {
                    Id = bobNotifId,
                    UserId = bobId,
                    Title = "Bob",
                    Body = "Secret",
                    Type = NotificationType.Message,
                    CreatedAt = baseTime,
                    UpdatedAt = baseTime,
                }
            );
            await db.SaveChangesAsync();
        }

        var countBefore = await alice.GetFromJsonAsync<JsonElement>("/notifications/unread-count");
        Assert.Equal(3, countBefore.GetProperty("count").GetInt32());

        var page1 = await alice.GetFromJsonAsync<JsonElement>("/notifications?limit=2");
        Assert.Equal(2, page1.GetProperty("notifications").GetArrayLength());
        var cursor = page1.GetProperty("next_cursor").GetString();
        Assert.NotNull(cursor);

        var page2 = await alice.GetFromJsonAsync<JsonElement>(
            $"/notifications?limit=2&cursor={Uri.EscapeDataString(cursor!)}"
        );
        Assert.Equal(1, page2.GetProperty("notifications").GetArrayLength());
        Assert.Equal(JsonValueKind.Null, page2.GetProperty("next_cursor").ValueKind);

        // Attempt to mark own notification AND Bob's notification read.
        var markResponse = await alice.PostAsJsonAsync(
            "/notifications/mark-read",
            new { notification_ids = new[] { aliceIds[0], bobNotifId } }
        );
        Assert.Equal(HttpStatusCode.NoContent, markResponse.StatusCode);

        var aliceCount = await alice.GetFromJsonAsync<JsonElement>("/notifications/unread-count");
        var bobCount = await bob.GetFromJsonAsync<JsonElement>("/notifications/unread-count");
        Assert.Equal(2, aliceCount.GetProperty("count").GetInt32());
        Assert.Equal(1, bobCount.GetProperty("count").GetInt32());

        var markAll = await alice.PostAsync("/notifications/mark-all-read", null);
        Assert.Equal(HttpStatusCode.NoContent, markAll.StatusCode);
        var aliceZero = await alice.GetFromJsonAsync<JsonElement>("/notifications/unread-count");
        Assert.Equal(0, aliceZero.GetProperty("count").GetInt32());
    }

    [Fact]
    public async Task BroadcastRespectsPermissionsIdempotencyRoleTargetingAndCancel()
    {
        await using var root = new FanFanWebApplicationFactory(database);
        var telegram = new FakeTelegramClient();
        await using var app = CreateApp(root, telegram: telegram);

        var (staff, _, _, _) = await SignInAsync(
            app,
            role: "organizer",
            permissions: NotificationsSendPermissions
        );
        var (volunteer, volunteerId, _, _) = await SignInAsync(
            app,
            role: "volunteer",
            telegramId: 770001
        );
        var (visitor, visitorId, _, _) = await SignInAsync(
            app,
            role: "visitor",
            telegramId: 770002
        );

        await ExpectErrorAsync(
            await visitor.PostAsJsonAsync(
                "/notifications/broadcasts",
                new
                {
                    mailing_id = Guid.CreateVersion7(),
                    body = "Forbidden",
                    roles = VisitorRoles,
                }
            ),
            HttpStatusCode.Forbidden,
            ErrorCodes.AccessDenied
        );

        await ExpectErrorAsync(
            await staff.PostAsJsonAsync(
                "/notifications/broadcasts",
                new
                {
                    mailing_id = Guid.NewGuid(),
                    body = "Not v7",
                    roles = VisitorRoles,
                }
            ),
            HttpStatusCode.UnprocessableEntity,
            ErrorCodes.ValidationError
        );

        var mailingId = Guid.CreateVersion7();
        var send1 = await staff.PostAsJsonAsync(
            "/notifications/broadcasts",
            new
            {
                mailing_id = mailingId,
                body = "<b>Привет волонтёрам</b>",
                roles = VolunteerAndOrganizerRoles,
            }
        );
        Assert.Equal(HttpStatusCode.OK, send1.StatusCode);

        // Idempotent replay with reordered roles succeeds without duplicating.
        var replay = await staff.PostAsJsonAsync(
            "/notifications/broadcasts",
            new
            {
                mailing_id = mailingId,
                body = "<b>Привет волонтёрам</b>",
                roles = OrganizerAndVolunteerRoles,
            }
        );
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);

        // Same ID with changed body fails with 409.
        await ExpectErrorAsync(
            await staff.PostAsJsonAsync(
                "/notifications/broadcasts",
                new
                {
                    mailing_id = mailingId,
                    body = "Different text",
                    roles = VolunteerRoles,
                }
            ),
            HttpStatusCode.Conflict,
            ErrorCodes.MailingAlreadyExists
        );

        await WaitUntilAsync(async () =>
        {
            await using var scope = app.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
            var mailing = await db
                .Mailings.AsNoTracking()
                .SingleOrDefaultAsync(m => m.Id == mailingId);
            return mailing?.Status == MailingStatus.Finished
                && telegram.Sent.Any(s => s.ChatId == 770001);
        });

        // Volunteer received it; visitor did NOT.
        var volunteerFeed = await volunteer.GetFromJsonAsync<JsonElement>("/notifications");
        Assert.Contains(volunteerFeed.GetProperty("notifications").EnumerateArray(), n =>
            n.GetProperty("mailing_id").GetGuid() == mailingId
        );
        var visitorFeed = await visitor.GetFromJsonAsync<JsonElement>("/notifications");
        Assert.DoesNotContain(visitorFeed.GetProperty("notifications").EnumerateArray(), n =>
            n.GetProperty("mailing_id").GetGuid() == mailingId
        );

        // Broadcast appears in list_broadcasts.
        var list = await staff.GetFromJsonAsync<JsonElement>("/notifications/broadcasts?limit=10");
        Assert.Contains(list.GetProperty("mailings").EnumerateArray(), m =>
            m.GetProperty("id").GetGuid() == mailingId
        );

        // Cancel removes stored notifications and rejects a second cancel.
        var cancel = await staff.PostAsync($"/notifications/broadcasts/{mailingId}/cancel", null);
        Assert.Equal(HttpStatusCode.NoContent, cancel.StatusCode);
        await ExpectErrorAsync(
            await staff.PostAsync($"/notifications/broadcasts/{mailingId}/cancel", null),
            HttpStatusCode.Conflict,
            ErrorCodes.MailingCancelled
        );
        await ExpectErrorAsync(
            await staff.PostAsync(
                $"/notifications/broadcasts/{Guid.CreateVersion7()}/cancel",
                null
            ),
            HttpStatusCode.NotFound,
            ErrorCodes.MailingNotFound
        );

        await WaitUntilAsync(async () =>
        {
            await using var scope = app.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
            return !await db.Notifications.AnyAsync(n => n.MailingId == mailingId);
        });
    }

    [Fact]
    public async Task TestNotificationEnforcesCooldown()
    {
        await using var root = new FanFanWebApplicationFactory(database);
        await using var app = CreateApp(root);
        var (client, _, _, _) = await SignInAsync(app);

        var first = await client.PostAsync("/notifications/test", null);
        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);

        var second = await client.PostAsync("/notifications/test", null);
        Assert.True(second.Headers.Contains("Retry-After"));
        await ExpectErrorAsync(
            second,
            HttpStatusCode.TooManyRequests,
            ErrorCodes.TestNotificationTooFast
        );
    }

    [Fact]
    public async Task PushSubscriptionCrudEnforcesOwnership()
    {
        await using var root = new FanFanWebApplicationFactory(database);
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
            HttpStatusCode.UnprocessableEntity,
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
        await using var root = new FanFanWebApplicationFactory(database);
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
    public async Task DeliveryWorkerRetriesRecoversAndPrunesRevokedChannels()
    {
        await using var root = new FanFanWebApplicationFactory(database);
        var telegram = new FakeTelegramClient();
        var vk = new FakeVkClient();
        var push = new FakeWebPushClient();
        await using var app = CreateApp(root, telegram: telegram, vk: vk, push: push);

        var (_, userId, _, _) = await SignInAsync(app, telegramId: 990001, vkId: 990002);
        var endpoint = $"https://push.example/gone/{Guid.NewGuid():N}";
        var notificationId = Guid.CreateVersion7();
        var batchId = Guid.CreateVersion7();
        var now = DateTimeOffset.UtcNow;
        var tgAttempts = 0;

        telegram.Fault = id =>
        {
            if (id != 990001)
            {
                return null;
            }

            tgAttempts++;
            return tgAttempts == 1 ? new NotificationRetryAfterException(1) : null;
        };
        vk.Fault = id => id == 990002 ? new UserRevokedChannelException() : null;
        push.Handler = ep =>
            ep == endpoint
                ? new WebPushResult(StatusCodes.Status410Gone, null)
                : new WebPushResult(StatusCodes.Status201Created, null);

        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
            var sub = new PushSubscriptionEntity
            {
                UserId = userId,
                Endpoint = endpoint,
                P256dh = "k",
                Auth = "a",
            };
            db.PushSubscriptions.Add(sub);
            db.Notifications.Add(
                new NotificationEntity
                {
                    Id = notificationId,
                    UserId = userId,
                    Title = "Stage",
                    Body = "Go!",
                    Type = NotificationType.Broadcast,
                    CreatedAt = now,
                    UpdatedAt = now,
                }
            );
            db.NotificationDeliveries.AddRange(
                new NotificationDeliveryEntity
                {
                    BatchId = batchId,
                    NotificationId = notificationId,
                    Channel = DeliveryChannel.Telegram,
                    DestinationId = userId,
                    DueAt = now,
                },
                new NotificationDeliveryEntity
                {
                    BatchId = batchId,
                    NotificationId = notificationId,
                    Channel = DeliveryChannel.Vk,
                    DestinationId = userId,
                    DueAt = now,
                },
                new NotificationDeliveryEntity
                {
                    BatchId = batchId,
                    NotificationId = notificationId,
                    Channel = DeliveryChannel.Push,
                    DestinationId = sub.Id,
                    DueAt = now,
                }
            );
            await db.SaveChangesAsync();
        }

        var worker = app.Services.GetRequiredService<DeliveryWorker>();
        await worker.DeliverBatchAsync(
            new DeliverBatchCommand(batchId, DeliveryChannel.Telegram),
            CancellationToken.None
        );
        await worker.DeliverBatchAsync(
            new DeliverBatchCommand(batchId, DeliveryChannel.Vk),
            CancellationToken.None
        );
        await worker.DeliverBatchAsync(
            new DeliverBatchCommand(batchId, DeliveryChannel.Push),
            CancellationToken.None
        );

        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
            var user = await db.Users.AsNoTracking().SingleAsync(u => u.Id == userId);
            Assert.False(user.ReceiveVkNotifications);
            Assert.False(await db.PushSubscriptions.AnyAsync(s => s.Endpoint == endpoint));

            var tgRow = await db.NotificationDeliveries.SingleAsync(d =>
                d.BatchId == batchId && d.Channel == DeliveryChannel.Telegram
            );
            Assert.Equal(DeliveryStatus.Retry, tgRow.Status);
            Assert.Equal(1, tgRow.Attempts);

            // Make the retry immediately due to simulate the recovery sweep.
            tgRow.DueAt = DateTimeOffset.UtcNow.AddSeconds(-1);
            await db.SaveChangesAsync();
        }

        var due = await worker.FindDueBatchesAsync(CancellationToken.None);
        Assert.Contains(due, d => d.BatchId == batchId && d.Channel == DeliveryChannel.Telegram);
        await worker.DeliverBatchAsync(
            new DeliverBatchCommand(batchId, DeliveryChannel.Telegram),
            CancellationToken.None
        );

        // Duplicate delivery run must be a no-op.
        await worker.DeliverBatchAsync(
            new DeliverBatchCommand(batchId, DeliveryChannel.Telegram),
            CancellationToken.None
        );

        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
            var tgRow = await db
                .NotificationDeliveries.AsNoTracking()
                .SingleAsync(d => d.BatchId == batchId && d.Channel == DeliveryChannel.Telegram);
            Assert.Equal(DeliveryStatus.Accepted, tgRow.Status);
            Assert.Equal(2, tgRow.Attempts);
        }

        Assert.Single(telegram.Sent, s => s.ChatId == 990001);
    }

    [Fact]
    public async Task ScheduleChangeAndQuestAwardProduceNotificationsAndUndoRetracts()
    {
        await using var root = new FanFanWebApplicationFactory(database);
        await using var app = CreateApp(root);

        var (editor, editorId, _, _) = await SignInAsync(
            app,
            role: "organizer",
            permissions: ScheduleAndQuestPermissions
        );
        var (subscriber, subscriberId, subscriberNumber, _) = await SignInAsync(
            app,
            role: "visitor",
            receiveAnnouncements: true
        );

        Guid act1Id;
        Guid act2Id;
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
            await db
                .FestivalSettings.Where(s => s.Id == FestivalSettingsEntity.SingletonId)
                .ExecuteUpdateAsync(s =>
                    s.SetProperty(x => x.QuestEnabled, true)
                        .SetProperty(x => x.AnnouncementCooldownSeconds, 0)
                );
            var act1 = new ScheduleEntryEntity
            {
                Type = ScheduleEntryType.Event,
                SortOrder = 1001,
                Number = 901,
                Title = "Акт 1",
                DurationSeconds = 180,
            };
            var act2 = new ScheduleEntryEntity
            {
                Type = ScheduleEntryType.Event,
                SortOrder = 1002,
                Number = 902,
                Title = "Акт 2",
                DurationSeconds = 180,
            };
            db.ScheduleEntries.AddRange(act1, act2);
            db.ScheduleSubscriptions.Add(
                new ScheduleSubscriptionEntity
                {
                    UserId = subscriberId,
                    EventId = act2.Id,
                    LeadMinutes = 10,
                }
            );
            await db.SaveChangesAsync();
            act1Id = act1.Id;
            act2Id = act2.Id;
        }

        var setCurrent = await editor.PutAsJsonAsync(
            "/schedule/current",
            new { event_id = act1Id }
        );
        Assert.Equal(HttpStatusCode.NoContent, setCurrent.StatusCode);

        await WaitUntilAsync(async () =>
        {
            await using var scope = app.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
            return await db.Notifications.AnyAsync(n =>
                    n.UserId == subscriberId
                    && n.Type == NotificationType.ScheduleSubscription
                    && n.EventId == act2Id
                )
                && await db.Notifications.AnyAsync(n =>
                    n.UserId == subscriberId && n.Type == NotificationType.ScheduleChange
                )
                && await db.Notifications.AnyAsync(n =>
                    n.UserId == editorId && n.Type == NotificationType.ScheduleChange
                );
        });

        Guid changeId;
        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
            changeId = await db
                .ScheduleChanges.Where(c => c.ChangedEventId == act1Id)
                .Select(c => c.Id)
                .SingleAsync();
        }

        Assert.Equal(
            HttpStatusCode.NoContent,
            (await editor.DeleteAsync($"/schedule/changes/{changeId}")).StatusCode
        );

        await WaitUntilAsync(async () =>
        {
            await using var scope = app.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
            return !await db.Notifications.AnyAsync(n =>
                n.UserId == subscriberId
                && n.Type == NotificationType.ScheduleSubscription
                && n.EventId == act2Id
            );
        });

        // Quest award and cancel both notify the player.
        var awardId = Guid.CreateVersion7();
        var awardResp = await editor.PostAsJsonAsync(
            "/quest/awards",
            new
            {
                award_id = awardId,
                user_number = subscriberNumber,
                amount = 5,
                message = "За отличный вопрос",
            }
        );
        Assert.Equal(HttpStatusCode.Created, awardResp.StatusCode);

        await WaitUntilAsync(async () =>
        {
            await using var scope = app.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
            return await db.Notifications.AnyAsync(n =>
                n.UserId == subscriberId && n.Title == "+5 баллов в квесте"
            );
        });

        Assert.Equal(
            HttpStatusCode.NoContent,
            (await editor.PostAsync($"/quest/awards/{awardId}/cancel", null)).StatusCode
        );

        await WaitUntilAsync(async () =>
        {
            await using var scope = app.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
            return await db.Notifications.AnyAsync(n =>
                n.UserId == subscriberId && n.Title == "Начисление отменено"
            );
        });
    }

    [Fact]
    public async Task IndividualNotificationCommitsDeliveryCommandsWithDeliveryRows()
    {
        await using var root = new FanFanWebApplicationFactory(database);
        await using var app = CreateApp(root);
        var (_, userId, _, _) = await SignInAsync(app);
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        var fanOut = scope.ServiceProvider.GetRequiredService<NotificationFanOut>();
        var id = Guid.CreateVersion7();
        await fanOut.ExecuteAsync([
            new NewNotificationItem(
                id,
                userId,
                "Личное",
                "Сообщение",
                NotificationType.Message,
                null,
                null
            ),
        ]);
        Assert.Equal(2, await db.NotificationDeliveries.CountAsync(d => d.NotificationId == id));
        // Wolverine tracks durable local commands in the same context as delivery rows.
        Assert.False(db.ChangeTracker.HasChanges());
    }

    [Fact]
    public async Task SseDeliversNotificationCreatedOnlyToRecipient()
    {
        await using var root = new FanFanWebApplicationFactory(database);
        await using var app = CreateApp(root);

        var (alice, aliceId, _, _) = await SignInAsync(app);
        var (bob, _, _, _) = await SignInAsync(app);

        using var aliceCts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var bobCts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        using var aliceResp = await alice.GetAsync(
            "/events",
            HttpCompletionOption.ResponseHeadersRead,
            aliceCts.Token
        );
        using var bobResp = await bob.GetAsync(
            "/events",
            HttpCompletionOption.ResponseHeadersRead,
            bobCts.Token
        );
        using var aliceReader = new StreamReader(
            await aliceResp.Content.ReadAsStreamAsync(aliceCts.Token)
        );
        using var bobReader = new StreamReader(
            await bobResp.Content.ReadAsStreamAsync(bobCts.Token)
        );

        // Wait for connection_established handshake on both streams.
        Assert.Contains(
            "connection_established",
            await aliceReader.ReadLineAsync(aliceCts.Token),
            StringComparison.Ordinal
        );
        _ = await aliceReader.ReadLineAsync(aliceCts.Token);
        _ = await aliceReader.ReadLineAsync(aliceCts.Token);
        Assert.Contains(
            "connection_established",
            await bobReader.ReadLineAsync(bobCts.Token),
            StringComparison.Ordinal
        );

        await using (var scope = app.Services.CreateAsyncScope())
        {
            var fanOut = scope.ServiceProvider.GetRequiredService<NotificationFanOut>();
            await fanOut.ExecuteAsync([
                new NewNotificationItem(
                    Guid.CreateVersion7(),
                    aliceId,
                    "Личное",
                    "Только для Алисы",
                    NotificationType.Message,
                    "/notifications",
                    null
                ),
            ]);
        }

        string? eventLine = null;
        string? dataLine = null;
        while (!aliceCts.IsCancellationRequested)
        {
            var line = await aliceReader.ReadLineAsync(aliceCts.Token);
            if (line == "event: notification_created")
            {
                eventLine = line;
                dataLine = await aliceReader.ReadLineAsync(aliceCts.Token);
                break;
            }
        }

        Assert.Equal("event: notification_created", eventLine);
        Assert.NotNull(dataLine);
        using var payload = JsonDocument.Parse(dataLine!["data: ".Length..]);
        Assert.Equal("Только для Алисы", payload.RootElement.GetProperty("body").GetString());

        using var bobWait = new CancellationTokenSource(TimeSpan.FromMilliseconds(400));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            while (!bobWait.IsCancellationRequested)
            {
                var line = await bobReader.ReadLineAsync(bobWait.Token);
                if (line is not null && line.Contains("Только для Алисы", StringComparison.Ordinal))
                {
                    Assert.Fail("Bob received Alice's private notification.");
                }
            }
        });
    }

    [Fact]
    public async Task CancelledScheduleChangeLeavesRemindedByChangeIdUnset()
    {
        await using var root = new FanFanWebApplicationFactory(database);
        await using var app = CreateApp(root);

        var (_, userId, _, _) = await SignInAsync(app);
        Guid subscriptionId;
        Guid changeId;

        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
            var act1 = new ScheduleEntryEntity
            {
                Type = ScheduleEntryType.Event,
                SortOrder = 2001,
                Number = 951,
                Title = "Акт 1",
                DurationSeconds = 180,
                IsCurrent = true,
            };
            var act2 = new ScheduleEntryEntity
            {
                Type = ScheduleEntryType.Event,
                SortOrder = 2002,
                Number = 952,
                Title = "Акт 2",
                DurationSeconds = 180,
            };
            var sub = new ScheduleSubscriptionEntity
            {
                UserId = userId,
                EventId = act2.Id,
                LeadMinutes = 10,
            };
            var change = new ScheduleChangeEntity
            {
                Type = ScheduleChangeType.SetAsCurrent,
                ChangedEventId = act1.Id,
                UserId = userId,
                NextEventChanged = true,
                CreatedAt = DateTimeOffset.UtcNow,
            };
            db.ScheduleEntries.AddRange(act1, act2);
            db.ScheduleSubscriptions.Add(sub);
            db.Mailings.Add(
                new MailingEntity
                {
                    Id = change.MailingId,
                    Status = MailingStatus.Cancelled,
                    ByUserId = userId,
                    CreatedAt = DateTimeOffset.UtcNow,
                    UpdatedAt = DateTimeOffset.UtcNow,
                }
            );
            db.ScheduleChanges.Add(change);
            await db.SaveChangesAsync();
            subscriptionId = sub.Id;
            changeId = change.Id;
        }

        await using (var scope = app.Services.CreateAsyncScope())
        {
            var notifier = scope.ServiceProvider.GetRequiredService<ScheduleChangeNotifications>();
            await notifier.SendAsync(changeId, DateTimeOffset.UtcNow, CancellationToken.None);
        }

        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
            var refreshed = await db
                .ScheduleSubscriptions.AsNoTracking()
                .SingleAsync(s => s.Id == subscriptionId);
            Assert.Null(refreshed.RemindedByChangeId);
        }
    }

    [Fact]
    public async Task AbandonedBroadcastAndScheduleMailingsAreMarkedFailed()
    {
        await using var root = new FanFanWebApplicationFactory(database);
        await using var app = CreateApp(root);

        var (_, userId, _, _) = await SignInAsync(app);
        var pendingBroadcastId = Guid.CreateVersion7();
        var cancelledBroadcastId = Guid.CreateVersion7();
        var scheduleMailingId = Guid.CreateVersion7();
        Guid scheduleChangeId;

        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
            var now = DateTimeOffset.UtcNow;
            var change = new ScheduleChangeEntity
            {
                Type = ScheduleChangeType.SetAsCurrent,
                UserId = userId,
                MailingId = scheduleMailingId,
                CreatedAt = now,
            };
            db.Mailings.AddRange(
                new MailingEntity
                {
                    Id = pendingBroadcastId,
                    Status = MailingStatus.Pending,
                    ByUserId = userId,
                    Body = "Hi",
                    RolesJson = "[\"visitor\"]",
                    CreatedAt = now,
                    UpdatedAt = now,
                },
                new MailingEntity
                {
                    Id = cancelledBroadcastId,
                    Status = MailingStatus.Cancelled,
                    ByUserId = userId,
                    Body = "Bye",
                    RolesJson = "[\"visitor\"]",
                    CreatedAt = now,
                    UpdatedAt = now,
                },
                new MailingEntity
                {
                    Id = scheduleMailingId,
                    Status = MailingStatus.Pending,
                    ByUserId = userId,
                    CreatedAt = now,
                    UpdatedAt = now,
                }
            );
            db.ScheduleChanges.Add(change);
            await db.SaveChangesAsync();
            scheduleChangeId = change.Id;
        }

        await BackgroundJobs.MarkAbandonedMessageAsync(
            new ProcessBroadcastCommand(pendingBroadcastId, "Hi", [UserRole.Visitor]),
            app.Services,
            NullLogger.Instance
        );
        await BackgroundJobs.MarkAbandonedMessageAsync(
            new ProcessBroadcastCommand(cancelledBroadcastId, "Bye", [UserRole.Visitor]),
            app.Services,
            NullLogger.Instance
        );
        await BackgroundJobs.MarkAbandonedMessageAsync(
            new ScheduleUpdated(ChangeId: scheduleChangeId),
            app.Services,
            NullLogger.Instance
        );

        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
            Assert.Equal(
                MailingStatus.Failed,
                (await db.Mailings.FindAsync(pendingBroadcastId))!.Status
            );
            Assert.Equal(
                MailingStatus.Cancelled,
                (await db.Mailings.FindAsync(cancelledBroadcastId))!.Status
            );
            Assert.Equal(
                MailingStatus.Failed,
                (await db.Mailings.FindAsync(scheduleMailingId))!.Status
            );
        }
    }

    [Fact]
    public async Task LiveEventsClosesClientStreamsWhenBatchDispatchFails()
    {
        await using var root = new FanFanWebApplicationFactory(database);
        await using var app = CreateApp(root);

        var dbOptions = Options.Create(
            new DatabaseOptions
            {
                Host = database.Container.Hostname,
                Port = database.Container.GetMappedPublicPort(5432),
                User = "postgres",
                Name = "postgres",
                Password = "postgres",
            }
        );
        // Omit FanFanDbContext from this scope factory so batch reads fail deterministically.
        await using var brokenServices = new ServiceCollection().BuildServiceProvider();
        using var liveEvents = new LiveEvents(
            dbOptions,
            brokenServices.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<LiveEvents>.Instance
        );

        using var stopCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await liveEvents.StartAsync(stopCts.Token);
        try
        {
            var httpContext = new DefaultHttpContext
            {
                RequestAborted = stopCts.Token,
                RequestServices = app.Services,
            };
            httpContext.Response.Body = new MemoryStream();
            var lifetime = app.Services.GetRequiredService<IHostApplicationLifetime>();
            var streamTask = liveEvents.Stream(httpContext, lifetime).ExecuteAsync(httpContext);

            await WaitUntilAsync(() => Task.FromResult(httpContext.Response.Body.Length > 0));

            await using (var scope = app.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
                var signal = JsonSerializer.Serialize(new { batch_id = Guid.CreateVersion7() });
                await db.Database.ExecuteSqlAsync($"SELECT pg_notify('fanfan_live', {signal})");
            }

            var completed = await Task.WhenAny(
                streamTask,
                Task.Delay(TimeSpan.FromSeconds(5), stopCts.Token)
            );
            Assert.Same(streamTask, completed);
            await streamTask;
        }
        finally
        {
            await liveEvents.StopAsync(CancellationToken.None);
        }
    }
}
