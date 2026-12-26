using FanFan.Api.Data;
using FanFan.Api.Features.Notifications;
using FanFan.Api.Integrations.Messaging;
using FanFan.Api.Integrations.Push;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FanFan.Tests;

public sealed partial class NotificationTests
{
    [Fact]
    public async Task DeliveryWorkerRetriesRecoversAndPrunesRevokedChannels()
    {
        await using var root = await database.CreateAppAsync();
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
    public async Task IndividualNotificationCommitsDeliveryCommandsWithDeliveryRows()
    {
        await using var root = await database.CreateAppAsync();
        await using var app = CreateApp(root);
        var (_, userId, _, _) = await SignInAsync(app, telegramId: 123, vkId: 456);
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
    public async Task InboxUpgradePreservesBatchAndRowsWithoutDeliveries()
    {
        await using var root = await database.CreateAppAsync();
        await using var app = CreateApp(root);
        var (_, userId, _, _) = await SignInAsync(app);
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        const string previous = "20261221082223_RemoveAutomationAccounts";
        await db.Database.MigrateAsync(previous);
        var withDelivery = Guid.CreateVersion7();
        var inboxOnly = Guid.CreateVersion7();
        var batch = Guid.CreateVersion7();
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO "Notifications" ("Id", "UserId", "Title", "Body", "Type")
            VALUES
                ({withDelivery}, {userId}, 'One', 'Message', 'Broadcast'),
                ({inboxOnly}, {userId}, 'Two', 'Message', 'Quest');
            INSERT INTO "NotificationDeliveries" ("Id", "NotificationId", "Channel", "DestinationId", "BatchId")
            VALUES (gen_random_uuid(), {withDelivery}, 'Telegram', {userId}, {batch});
            """
        );
        await db.Database.MigrateAsync();
        var rows = await db.Notifications.ToDictionaryAsync(n => n.Id, n => n.BatchId);
        Assert.Equal(batch, rows[withDelivery]);
        Assert.Equal(inboxOnly, rows[inboxOnly]);
        await db.Database.MigrateAsync(previous);
        Assert.Equal(2, await db.Notifications.CountAsync());
        Assert.Equal(batch, await db.NotificationDeliveries.Select(d => d.BatchId).SingleAsync());
    }
}
