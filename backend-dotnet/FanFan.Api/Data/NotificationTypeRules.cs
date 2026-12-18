namespace FanFan.Api.Data;

public static class NotificationTypeRules
{
    public static readonly TimeSpan ScheduleLifetime = TimeSpan.FromMinutes(10);

    public static bool IsSchedule(this NotificationType type) =>
        type is NotificationType.ScheduleChange or NotificationType.ScheduleSubscription;

    public static bool IsTimeSensitive(this NotificationType type) =>
        type
            is NotificationType.ScheduleChange
                or NotificationType.ScheduleSubscription
                or NotificationType.Broadcast
                or NotificationType.Message;

    public static bool IsReplacedByLater(this NotificationType type) =>
        type is NotificationType.ScheduleChange;

    public static TimeSpan? RemainingLifetime(
        NotificationType type,
        DateTimeOffset createdAt,
        DateTimeOffset now
    ) => type.IsSchedule() ? ScheduleLifetime - (now - createdAt) : null;

    public static bool IsStale(
        NotificationType type,
        DateTimeOffset createdAt,
        DateTimeOffset now
    ) => RemainingLifetime(type, createdAt, now) is { } remaining && remaining < TimeSpan.Zero;
}
