using System.Net;
using System.Text.Json;
using FanFan.Api.Common;
using FanFan.Api.Data;
using FanFan.Api.Features.Notifications;
using FanFan.Api.Features.Realtime;
using FanFan.Api.Jobs;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace FanFan.Tests;

public sealed partial class NotificationTests
{
    [Fact]
    public async Task BroadcastRespectsPermissionsIdempotencyRoleTargetingAndCancel()
    {
        await using var root = await database.CreateAppAsync();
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
                    mailingId = Guid.CreateVersion7(),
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
                    mailingId = Guid.NewGuid(),
                    body = "Not v7",
                    roles = VisitorRoles,
                }
            ),
            HttpStatusCode.BadRequest,
            ErrorCodes.ValidationError
        );

        var mailingId = Guid.CreateVersion7();
        var send1 = await staff.PostAsJsonAsync(
            "/notifications/broadcasts",
            new
            {
                mailingId = mailingId,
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
                mailingId = mailingId,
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
                    mailingId = mailingId,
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
            n.GetProperty("mailingId").GetGuid() == mailingId
        );
        var visitorFeed = await visitor.GetFromJsonAsync<JsonElement>("/notifications");
        Assert.DoesNotContain(visitorFeed.GetProperty("notifications").EnumerateArray(), n =>
            n.GetProperty("mailingId").GetGuid() == mailingId
        );

        // Broadcast appears in list_broadcasts.
        var list = await staff.GetFromJsonAsync<JsonElement>("/notifications/broadcasts?limit=10");
        Assert.Contains(list.GetProperty("mailings").EnumerateArray(), m =>
            m.GetProperty("id").GetGuid() == mailingId
        );

        // Cancel removes stored notifications and rejects a second cancel.
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var reader = new StreamReader(
            await volunteer.GetStreamAsync("/events", timeout.Token)
        );
        await SseFrames.ReadFrameAsync(reader, "connection_established", timeout.Token);
        var cancel = await staff.PostAsync($"/notifications/broadcasts/{mailingId}/cancel", null);
        Assert.Equal(HttpStatusCode.NoContent, cancel.StatusCode);
        await SseFrames.ReadFrameAsync(reader, "notifications_updated", timeout.Token);
        var feed = await volunteer.GetFromJsonAsync<JsonElement>("/notifications");
        Assert.Empty(feed.GetProperty("notifications").EnumerateArray());
        var count = await volunteer.GetFromJsonAsync<JsonElement>("/notifications/unread-count");
        Assert.Equal(0, count.GetProperty("count").GetInt32());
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
    public async Task AbandonedBroadcastAndScheduleMailingsAreMarkedFailed()
    {
        await using var root = await database.CreateAppAsync();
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
}
