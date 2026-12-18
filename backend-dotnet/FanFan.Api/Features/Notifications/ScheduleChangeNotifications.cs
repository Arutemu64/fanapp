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
    private const int ReminderPositionsAhead = 2;
    private const int WaitRoundingFromMinutes = 10;
    private const int WaitRoundingStepMinutes = 5;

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
                .AppSettings.AsNoTracking()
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

    private static string? ClassifySubscription(
        ScheduleSubscriptionEntity sub,
        ScheduleChangeEntity change,
        bool reminderDue,
        List<Guid> remindedIds,
        List<Guid> rearmedIds
    )
    {
        var isOwnChange = sub.EventId == change.ChangedEventId;
        if (isOwnChange && change.Type == ScheduleChangeType.SetAsCurrent)
        {
            return "started";
        }

        if (isOwnChange)
        {
            if (reminderDue)
            {
                remindedIds.Add(sub.Id);
            }
            else
            {
                rearmedIds.Add(sub.Id);
            }

            return "changed";
        }

        if (reminderDue && (sub.RemindedByChangeId is null || sub.RemindedByChangeId == change.Id))
        {
            remindedIds.Add(sub.Id);
            return "soon";
        }

        return null;
    }

    private static Dictionary<Guid, int> ComputePositions(List<ScheduleEntryEntity> entries)
    {
        var positions = new Dictionary<Guid, int>();
        var position = 0;
        foreach (var entry in entries)
        {
            if (entry.Type == ScheduleEntryType.Event && !entry.IsSkipped)
            {
                positions[entry.Id] = ++position;
            }
        }

        return positions;
    }

    private static Dictionary<int, int?> ComputeSecondsAhead(
        List<ScheduleEntryEntity> entries,
        Dictionary<Guid, int> positions,
        int currentPosition,
        int changeoverSeconds
    )
    {
        var result = new Dictionary<int, int?>();
        var elapsed = 0;
        var planned = 0;
        foreach (var entry in entries)
        {
            if (
                entry.Type != ScheduleEntryType.Event
                || !positions.TryGetValue(entry.Id, out var pos)
                || pos < currentPosition
            )
            {
                continue;
            }

            result[pos] = planned > 0 ? elapsed : null;
            elapsed += entry.DurationSeconds + changeoverSeconds;
            planned += entry.DurationSeconds;
        }

        return result;
    }

    private static ScheduleEntryEntity? FindNextEvent(
        List<ScheduleEntryEntity> entries,
        ScheduleEntryEntity? current
    )
    {
        if (current is null)
        {
            return null;
        }

        var idx = entries.IndexOf(current);
        return entries
            .Skip(idx + 1)
            .FirstOrDefault(e => e.Type == ScheduleEntryType.Event && !e.IsSkipped);
    }

    public static bool IsReminderDue(int leadMinutes, int positionsAhead, int? secondsAhead)
    {
        if (positionsAhead <= 0)
        {
            return false;
        }

        if (positionsAhead <= ReminderPositionsAhead)
        {
            return true;
        }

        return secondsAhead is { } sec && sec <= leadMinutes * 60;
    }

    public static int RoundWaitMinutes(int seconds)
    {
        var minutes = (int)Math.Ceiling(seconds / 60.0);
        if (minutes >= WaitRoundingFromMinutes)
        {
            var steps = (int)Math.Ceiling(minutes / (double)WaitRoundingStepMinutes);
            minutes = steps * WaitRoundingStepMinutes;
        }

        return minutes;
    }

    private static string? FormatReason(ScheduleChangeEntity change)
    {
        var target = change.ChangedEvent;
        if (target is null && change.Type == ScheduleChangeType.SetAsCurrent)
        {
            target = change.RelatedEntry;
        }

        if (target is null)
        {
            return null;
        }

        var label = target.Number is { } number
            ? $"№{number.ToString("000", CultureInfo.InvariantCulture)}"
            : $"«{target.Title}»";

        return change.Type switch
        {
            ScheduleChangeType.SetAsCurrent when change.ChangedEvent is null =>
                $"Выступление {label} больше не текущее",
            ScheduleChangeType.SetAsCurrent => $"Выступление {label} началось",
            ScheduleChangeType.Moved => $"Выступление {label} перенесено",
            ScheduleChangeType.Skipped => $"Выступление {label} было снято",
            ScheduleChangeType.Unskipped => $"Выступление {label} вернулось",
            _ => null,
        };
    }

    internal static string FormatGlobalAnnouncement(
        ScheduleEntryEntity current,
        ScheduleEntryEntity? next
    )
    {
        var builder = new StringBuilder();
        builder.Append("<b>Сейчас:</b> ");
        if (current.Number is { } currentNum)
        {
            builder.Append(CultureInfo.InvariantCulture, $"№{currentNum:000} ");
        }

        builder.Append(CultureInfo.InvariantCulture, $"<b>{EscapeHtml(current.Title)}</b>");
        if (next is not null)
        {
            builder.Append("\n<b>Затем:</b> ");
            if (next.Number is { } nextNum)
            {
                builder.Append(CultureInfo.InvariantCulture, $"№{nextNum:000} ");
            }

            builder.Append(EscapeHtml(next.Title));
        }

        return builder.ToString();
    }

    internal static string FormatSubscriptionBody(
        string kind,
        ScheduleEntryEntity entry,
        int? positionsAhead,
        int? minutesAhead,
        string? reasonMsg
    )
    {
        var encodedTitle = EscapeHtml(entry.Title);
        var label = entry.Number is { } num
            ? $"№{num.ToString("000", CultureInfo.InvariantCulture)} «{encodedTitle}»"
            : $"«{encodedTitle}»";

        if (kind == "started")
        {
            return $"<b>Выступление {label} началось</b>";
        }

        if (kind == "soon" && positionsAhead is { } ahead)
        {
            return $"До выступления <b>{label}</b> {FormatWait(ahead, minutesAhead)}";
        }

        var encodedReason = EscapeHtml(reasonMsg ?? string.Empty);
        if (positionsAhead is { } remaining && remaining > 0)
        {
            return $"{encodedReason}\nДо него {FormatWait(remaining, minutesAhead)}";
        }

        return encodedReason;
    }

    // Escape only HTML metacharacters so Russian guillemets («») stay literal, matching Jinja2.
    private static string EscapeHtml(string value) =>
        value
            .Replace("&", "&amp;", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace(">", "&gt;", StringComparison.Ordinal)
            .Replace("\"", "&quot;", StringComparison.Ordinal)
            .Replace("'", "&#39;", StringComparison.Ordinal);

    private static string FormatWait(int positionsAhead, int? minutesAhead)
    {
        var actWord = NotificationFormatting.Pluralize(
            positionsAhead,
            "выступление",
            "выступления",
            "выступлений"
        );
        var text = $"осталось <b>{positionsAhead} {actWord}</b>";
        if (minutesAhead is { } totalMinutes && totalMinutes > 0)
        {
            text += $", примерно {FormatWaitTime(totalMinutes)}";
        }

        return text;
    }

    private static string FormatWaitTime(int totalMinutes)
    {
        var hours = totalMinutes / 60;
        var minutes = totalMinutes % 60;
        var parts = new List<string>(2);
        if (hours > 0)
        {
            parts.Add($"{hours} {NotificationFormatting.Pluralize(hours, "час", "часа", "часов")}");
        }

        if (minutes > 0)
        {
            parts.Add(
                $"{minutes} {NotificationFormatting.Pluralize(minutes, "минута", "минуты", "минут")}"
            );
        }

        return string.Join(' ', parts);
    }
}
