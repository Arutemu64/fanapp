using System.Globalization;
using System.Text;
using FanFan.Api.Common;
using FanFan.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace FanFan.Api.Features.Notifications;

public sealed partial class ScheduleChangeNotifications(
    FanFanDbContext db,
    NotificationFanOut fanOut,
    TimeProvider clock,
    ILogger<ScheduleChangeNotifications> logger
)
{
    [LoggerMessage(
        1,
        LogLevel.Warning,
        "Stale schedule change {ScheduleChangeId} dropped without notifications"
    )]
    private static partial void LogStaleChange(ILogger logger, Guid scheduleChangeId);

    [LoggerMessage(
        2,
        LogLevel.Information,
        "Schedule change {ScheduleChangeId} undone before its fan-out finished"
    )]
    private static partial void LogUndoneChange(ILogger logger, Guid scheduleChangeId);

    public async Task SendAsync(
        Guid scheduleChangeId,
        DateTimeOffset? occurredAt,
        CancellationToken ct
    )
    {
        var change = await db
            .ScheduleChanges.AsNoTracking()
            .Include(c => c.ChangedEvent)
            .Include(c => c.RelatedEntry)
            .Include(c => c.User)
            .SingleOrDefaultAsync(c => c.Id == scheduleChangeId, ct);
        if (change is null)
        {
            return;
        }

        var referenceTime = occurredAt ?? change.CreatedAt;
        if (clock.GetUtcNow() - referenceTime > NotificationTypeRules.ScheduleLifetime)
        {
            LogStaleChange(logger, change.Id);
            await MarkMailingFailedAsync(change.MailingId, ct);
            return;
        }

        var entries = await db
            .ScheduleEntries.AsNoTracking()
            .OrderBy(e => e.SortOrder)
            .ToListAsync(ct);

        var positions = ComputePositions(entries);
        var currentEvent = entries.SingleOrDefault(e => e.IsCurrent);
        var nextEvent = FindNextEvent(entries, currentEvent);
        var reasonMsg = FormatReason(change);
        var notifications = new List<NewNotificationItem>();

        SubscriptionReminderUpdates? reminderUpdates = null;
        if (change.ChangedEvent is not null)
        {
            var changeoverSeconds = await db
                .FestivalSettings.AsNoTracking()
                .Select(s => s.ScheduleChangeoverSeconds)
                .SingleAsync(ct);
            reminderUpdates = await AppendSubscriptionNotificationsAsync(
                change,
                entries,
                positions,
                currentEvent,
                changeoverSeconds,
                reasonMsg,
                notifications,
                ct
            );
        }

        if (change.NextEventChanged && currentEvent is not null)
        {
            await AppendGlobalAnnouncementsAsync(
                change,
                currentEvent,
                nextEvent,
                notifications,
                ct
            );
        }

        await AppendEditorNotificationsAsync(change, reasonMsg, notifications, ct);

        try
        {
            await fanOut.ExecuteAsync(notifications, change.MailingId, reminderUpdates, ct);
        }
        catch (ConflictException ex) when (ex.Code == ErrorCodes.MailingCancelled)
        {
            LogUndoneChange(logger, change.Id);
        }
    }

    private async Task<SubscriptionReminderUpdates> AppendSubscriptionNotificationsAsync(
        ScheduleChangeEntity change,
        List<ScheduleEntryEntity> entries,
        Dictionary<Guid, int> positions,
        ScheduleEntryEntity? currentEvent,
        int changeoverSeconds,
        string? reasonMsg,
        List<NewNotificationItem> notifications,
        CancellationToken ct
    )
    {
        int? currentPosition =
            currentEvent is not null && positions.TryGetValue(currentEvent.Id, out var cp)
                ? cp
                : null;
        var secondsAheadByPosition = currentPosition is { } pos
            ? ComputeSecondsAhead(entries, positions, pos, changeoverSeconds)
            : [];

        var subscriptions = await db
            .ScheduleSubscriptions.Include(s => s.Event)
            .Where(s =>
                s.EventId == change.ChangedEventId
                || (currentPosition != null && !s.Event.IsSkipped)
            )
            .ToListAsync(ct);

        var remindedIds = new List<Guid>();
        var rearmedIds = new List<Guid>();
        foreach (var sub in subscriptions)
        {
            int? eventPosition = positions.TryGetValue(sub.EventId, out var ep) ? ep : null;
            if (
                sub.EventId != change.ChangedEventId
                && (
                    currentPosition is null
                    || eventPosition is null
                    || eventPosition < currentPosition
                )
            )
            {
                continue;
            }

            int? positionsAhead = null;
            int? minutesAhead = null;
            var reminderDue = false;
            if (eventPosition is { } epVal && currentPosition is { } cpVal)
            {
                positionsAhead = epVal - cpVal;
                int? secondsAhead = secondsAheadByPosition.GetValueOrDefault(epVal);
                if (secondsAhead is { } sec)
                {
                    minutesAhead = RoundWaitMinutes(sec);
                }

                reminderDue = IsReminderDue(sub.LeadMinutes, positionsAhead.Value, secondsAhead);
            }

            var kind = ClassifySubscription(sub, change, reminderDue, remindedIds, rearmedIds);
            if (kind is null)
            {
                continue;
            }

            var title = kind switch
            {
                "started" => "Уже на сцене",
                "soon" => "Скоро на сцене",
                _ => "Выступление из подписок изменилось",
            };
            var body = FormatSubscriptionBody(
                kind,
                sub.Event,
                positionsAhead,
                minutesAhead,
                reasonMsg
            );
            notifications.Add(
                new NewNotificationItem(
                    Id: NotificationFormatting.ScheduleNotificationIdFor(
                        change.Id,
                        sub.UserId,
                        $"subscription:{sub.Id}"
                    ),
                    UserId: sub.UserId,
                    Title: title,
                    Body: body,
                    Type: NotificationType.ScheduleSubscription,
                    Path: "/schedule",
                    MailingId: change.MailingId,
                    EventId: sub.EventId
                )
            );
        }

        return new SubscriptionReminderUpdates(remindedIds, rearmedIds, change.Id);
    }

    private async Task AppendGlobalAnnouncementsAsync(
        ScheduleChangeEntity change,
        ScheduleEntryEntity currentEvent,
        ScheduleEntryEntity? nextEvent,
        List<NewNotificationItem> notifications,
        CancellationToken ct
    )
    {
        var recipients = await db
            .Users.AsNoTracking()
            .Where(u => u.ReceiveAllAnnouncements)
            .Select(u => u.Id)
            .ToListAsync(ct);

        var body = FormatGlobalAnnouncement(currentEvent, nextEvent);
        foreach (var userId in recipients)
        {
            notifications.Add(
                new NewNotificationItem(
                    Id: NotificationFormatting.ScheduleNotificationIdFor(
                        change.Id,
                        userId,
                        "announcement"
                    ),
                    UserId: userId,
                    Title: "На сцене",
                    Body: body,
                    Type: NotificationType.ScheduleChange,
                    Path: "/schedule",
                    MailingId: change.MailingId
                )
            );
        }
    }

    private async Task AppendEditorNotificationsAsync(
        ScheduleChangeEntity change,
        string? reasonMsg,
        List<NewNotificationItem> notifications,
        CancellationToken ct
    )
    {
        if (change.User is null || change.User.Id == UserEntity.StageConsoleUserId)
        {
            return;
        }

        var editorIds = await db
            .UserPermissions.AsNoTracking()
            .Where(p =>
                p.Permission == Permissions.ScheduleManage
                && p.UserId != UserEntity.StageConsoleUserId
            )
            .Select(p => p.UserId)
            .Distinct()
            .ToListAsync(ct);

        var encodedUsername = EscapeHtml(change.User.Username);
        var encodedReason = EscapeHtml(reasonMsg ?? string.Empty);
        var body = $"@{encodedUsername} сделал изменение в программе: {encodedReason}";
        foreach (var editorId in editorIds)
        {
            notifications.Add(
                new NewNotificationItem(
                    Id: NotificationFormatting.ScheduleNotificationIdFor(
                        change.Id,
                        editorId,
                        "editor"
                    ),
                    UserId: editorId,
                    Title: "Изменение программы",
                    Body: body,
                    Type: NotificationType.ScheduleChange,
                    Path: "/schedule/changes",
                    MailingId: change.MailingId
                )
            );
        }
    }

    private async Task MarkMailingFailedAsync(Guid mailingId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        await db
            .Mailings.Where(m => m.Id == mailingId && m.Status == MailingStatus.Pending)
            .ExecuteUpdateAsync(
                s =>
                    s.SetProperty(m => m.Status, MailingStatus.Failed)
                        .SetProperty(m => m.UpdatedAt, now),
                ct
            );
    }
}
