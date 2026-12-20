using System.Globalization;
using System.Text;
using FanFan.Api.Data;

namespace FanFan.Api.Features.Notifications;

public sealed partial class ScheduleChangeNotifications
{
    private const int ReminderPositionsAhead = 2;
    private const int WaitRoundingFromMinutes = 10;
    private const int WaitRoundingStepMinutes = 5;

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
