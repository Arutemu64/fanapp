using FanFan.Api.Data;
using FanFan.Api.Features.Notifications;
using FanFan.Api.Integrations.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FanFan.Tests;

public sealed partial class NotificationTests
{
    [Theory]
    [InlineData(9)]
    [InlineData(11)]
    public async Task DelayedScheduleChangeKeepsOriginalDeadline(int ageMinutes)
    {
        await using var root = await database.CreateAppAsync();
        await using var app = CreateApp(root);
        var (_, userId, _, _) = await SignInAsync(app, receiveAnnouncements: true);
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        var now = DateTimeOffset.UtcNow;
        var started = now.AddMinutes(-ageMinutes);
        var entry = new ScheduleEntryEntity
        {
            Type = ScheduleEntryType.Event,
            SortOrder = 2001,
            Number = 951,
            Title = "Акт",
            DurationSeconds = 180,
            IsCurrent = true,
        };
        var change = new ScheduleChangeEntity
        {
            Type = ScheduleChangeType.SetAsCurrent,
            ChangedEventId = entry.Id,
            UserId = userId,
            NextEventChanged = true,
            CreatedAt = started,
        };
        db.ScheduleEntries.Add(entry);
        db.Mailings.Add(
            new MailingEntity
            {
                Id = change.MailingId,
                CreatedAt = started,
                UpdatedAt = started,
            }
        );
        db.ScheduleChanges.Add(change);
        await db.SaveChangesAsync();
        await scope
            .ServiceProvider.GetRequiredService<ScheduleChangeNotifications>()
            .SendAsync(change.Id, started, CancellationToken.None);
        if (ageMinutes == 11)
        {
            var mailing = await db
                .Mailings.AsNoTracking()
                .SingleAsync(m => m.Id == change.MailingId);
            Assert.Equal(MailingStatus.Failed, mailing.Status);
            Assert.False(await db.Notifications.AnyAsync(n => n.MailingId == change.MailingId));
            Assert.False(await db.NotificationDeliveries.AnyAsync());
            return;
        }
        var row = await db.Notifications.SingleAsync(n =>
            n.MailingId == change.MailingId && n.UserId == userId
        );

        Assert.True(NotificationTypeRules.IsStale(row.Type, row.CreatedAt, started.AddMinutes(11)));
        Assert.False(NotificationTypeRules.IsStale(row.Type, row.CreatedAt, now));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OnlyNewerStageAlertsReplaceLegacyStageAlerts(bool hasCurrentEventId)
    {
        await using var root = await database.CreateAppAsync();
        var push = new FakeWebPushClient();
        await using var app = CreateApp(root, push: push);
        var (_, userId, _, _) = await SignInAsync(
            app,
            receiveAnnouncements: true,
            permissions: ScheduleAndQuestPermissions
        );
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        var now = DateTimeOffset.UtcNow;
        var sub = new PushSubscriptionEntity
        {
            UserId = userId,
            Endpoint = "https://push.example/device",
            P256dh = "k",
            Auth = "a",
        };
        db.PushSubscriptions.Add(sub);
        var act = new ScheduleEntryEntity
        {
            Type = ScheduleEntryType.Event,
            SortOrder = 2001,
            Number = 951,
            Title = "Акт",
            DurationSeconds = 180,
            IsCurrent = true,
        };
        db.ScheduleEntries.Add(act);
        NotificationEntity MakeRow(
            string path,
            NotificationType type,
            DateTimeOffset time,
            Guid? currentEventId = null
        )
        {
            var mailing = new MailingEntity
            {
                Id = Guid.CreateVersion7(),
                Status = MailingStatus.Finished,
                CreatedAt = time,
                UpdatedAt = time,
            };
            db.Mailings.Add(mailing);
            var row = new NotificationEntity
            {
                Id = Guid.CreateVersion7(),
                UserId = userId,
                MailingId = mailing.Id,
                Title = "Тема",
                Body = "Текст",
                Path = path,
                CurrentEventId = currentEventId,
                Type = type,
                CreatedAt = time,
                UpdatedAt = time,
            };
            db.Notifications.Add(row);
            return row;
        }
        var legacyStage = MakeRow("/schedule", NotificationType.ScheduleChange, now.AddMinutes(-2));
        var stage = MakeRow(
            "/schedule",
            NotificationType.ScheduleChange,
            now.AddMinutes(-1),
            hasCurrentEventId ? act.Id : null
        );
        var editor = MakeRow("/schedule/changes", NotificationType.ScheduleChange, now);
        var first = MakeRow("/notifications", NotificationType.Broadcast, now.AddSeconds(-1));
        var second = MakeRow("/notifications", NotificationType.Broadcast, now);
        await db.SaveChangesAsync();
        var sender = scope.ServiceProvider.GetRequiredService<PushSender>();
        var superseded = await Assert.ThrowsAsync<UserNotReachableException>(() =>
            sender.SendPushAsync(legacyStage.Id, sub.Id, CancellationToken.None)
        );
        Assert.Equal("NotificationSuperseded", superseded.Message);
        await sender.SendPushAsync(stage.Id, sub.Id, CancellationToken.None);
        await sender.SendPushAsync(first.Id, sub.Id, CancellationToken.None);
        await sender.SendPushAsync(second.Id, sub.Id, CancellationToken.None);
        await sender.SendPushAsync(editor.Id, sub.Id, CancellationToken.None);
        Assert.Equal(4, push.Sent.Count);
        Assert.Equal("schedule", push.Sent.First().Topic);
        Assert.All(push.Sent.Skip(1), send => Assert.Null(send.Topic));
        if (hasCurrentEventId)
        {
            act.IsCurrent = false;
            await db.SaveChangesAsync();
            await Assert.ThrowsAsync<UserNotReachableException>(() =>
                sender.SendPushAsync(stage.Id, sub.Id, CancellationToken.None)
            );
        }
    }

    [Fact]
    public async Task OvertakenStartDoesNotAnnounceTwoCurrentActs()
    {
        await using var root = await database.CreateAppAsync();
        await using var app = CreateApp(root);
        var (_, userId, _, _) = await SignInAsync(app, receiveAnnouncements: true);
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        var started = DateTimeOffset.UtcNow.AddMinutes(-4);
        var a = new ScheduleEntryEntity
        {
            Type = ScheduleEntryType.Event,
            SortOrder = 2001,
            Number = 951,
            Title = "Первый",
            DurationSeconds = 180,
        };
        var b = new ScheduleEntryEntity
        {
            Type = ScheduleEntryType.Event,
            SortOrder = 2002,
            Number = 952,
            Title = "Второй",
            DurationSeconds = 180,
            IsCurrent = true,
        };
        var change = new ScheduleChangeEntity
        {
            Type = ScheduleChangeType.SetAsCurrent,
            ChangedEventId = a.Id,
            UserId = userId,
            NextEventChanged = true,
            CreatedAt = started,
        };
        db.ScheduleEntries.AddRange(a, b);
        db.ScheduleSubscriptions.Add(
            new ScheduleSubscriptionEntity
            {
                UserId = userId,
                EventId = a.Id,
                LeadMinutes = 10,
            }
        );
        db.Mailings.Add(
            new MailingEntity
            {
                Id = change.MailingId,
                CreatedAt = started,
                UpdatedAt = started,
            }
        );
        db.ScheduleChanges.Add(change);
        await db.SaveChangesAsync();
        await scope
            .ServiceProvider.GetRequiredService<ScheduleChangeNotifications>()
            .SendAsync(change.Id, started, CancellationToken.None);
        var rows = await db
            .Notifications.Where(n => n.MailingId == change.MailingId && n.UserId == userId)
            .ToListAsync();
        Assert.Empty(rows);
        Assert.Equal(
            MailingStatus.Finished,
            (await db.Mailings.AsNoTracking().SingleAsync(m => m.Id == change.MailingId)).Status
        );
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UncertainTelegramOutcomeIsTerminal(bool leaseExpired)
    {
        await using var root = await database.CreateAppAsync();
        var telegram = new FakeTelegramClient();
        await using var app = CreateApp(root, telegram: telegram);
        var (_, userId, _, _) = await SignInAsync(app, telegramId: 5100101);
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        var id = Guid.CreateVersion7();
        var batchId = Guid.CreateVersion7();
        var now = DateTimeOffset.UtcNow;
        db.Notifications.Add(
            new NotificationEntity
            {
                Id = id,
                UserId = userId,
                Type = NotificationType.Broadcast,
                Title = "Тема",
                Body = "Текст",
                CreatedAt = now,
                UpdatedAt = now,
            }
        );
        db.NotificationDeliveries.Add(
            new NotificationDeliveryEntity
            {
                BatchId = batchId,
                NotificationId = id,
                Channel = DeliveryChannel.Telegram,
                Status = leaseExpired ? DeliveryStatus.Sending : DeliveryStatus.Pending,
                Lease = leaseExpired ? Guid.CreateVersion7() : null,
                Attempts = leaseExpired ? 1 : 0,
                DestinationId = userId,
                DueAt = now,
            }
        );
        await db.SaveChangesAsync();
        telegram.Fault = chatId =>
        {
            telegram.Sent.Enqueue((chatId, "Текст"));
            return new TimeoutException();
        };
        var worker = app.Services.GetRequiredService<DeliveryWorker>();
        var command = new DeliverBatchCommand(batchId, DeliveryChannel.Telegram);
        await worker.DeliverBatchAsync(command, CancellationToken.None);
        var delivery = await db
            .NotificationDeliveries.AsNoTracking()
            .SingleAsync(d => d.NotificationId == id);
        Assert.Equal(DeliveryStatus.Ambiguous, delivery.Status);
        Assert.Null(delivery.DueAt);
        await worker.DeliverBatchAsync(command, CancellationToken.None);
        Assert.Equal(1, delivery.Attempts);
        Assert.Null(delivery.Lease);
        if (leaseExpired)
        {
            Assert.Empty(telegram.Sent);
        }
        else
        {
            Assert.Single(telegram.Sent);
        }
    }
}
