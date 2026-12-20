using FanFan.Api.Data;
using FanFan.Api.Features.Notifications;
using Microsoft.EntityFrameworkCore;

namespace FanFan.Api.Features.Realtime;

public sealed record ScheduleUpdated(
    Guid? ChangeId = null,
    Guid? RetractedMailingId = null,
    DateTimeOffset? OccurredAt = null
);

public static class ScheduleUpdatedHandler
{
    public static async Task Handle(
        ScheduleUpdated message,
        IServiceScopeFactory scopes,
        CancellationToken ct
    )
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        // Send only an invalidation. Even a delayed retry makes clients read the latest version.
        const string signal = """{"event":"schedule_updated"}""";
        await db.Database.ExecuteSqlAsync($"SELECT pg_notify('fanfan_live', {signal})", ct);

        if (message.RetractedMailingId is { } retractedMailingId)
        {
            var notifications = scope.ServiceProvider.GetRequiredService<NotificationService>();
            await notifications.DeleteMailingNotificationsAsync(retractedMailingId, ct);
        }

        if (message.ChangeId is { } changeId)
        {
            var scheduleNotifications =
                scope.ServiceProvider.GetRequiredService<ScheduleChangeNotifications>();
            await scheduleNotifications.SendAsync(changeId, message.OccurredAt, ct);
        }
    }
}
