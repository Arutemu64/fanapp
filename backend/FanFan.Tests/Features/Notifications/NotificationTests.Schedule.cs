using System.Net;
using FanFan.Api.Data;
using FanFan.Api.Features.Notifications;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FanFan.Tests;

public sealed partial class NotificationTests
{
    [Fact]
    public async Task ScheduleChangeAndQuestAwardProduceNotificationsAndUndoRetracts()
    {
        await using var root = await database.CreateAppAsync();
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

        var setCurrent = await editor.PutAsJsonAsync("/schedule/current", new { eventId = act1Id });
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
                awardId = awardId,
                userNumber = subscriberNumber,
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
    public async Task CancelledScheduleChangeLeavesRemindedByChangeIdUnset()
    {
        await using var root = await database.CreateAppAsync();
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
}
