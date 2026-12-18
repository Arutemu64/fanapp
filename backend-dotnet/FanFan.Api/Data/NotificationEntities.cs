using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;

namespace FanFan.Api.Data;

public enum MailingStatus
{
    [JsonStringEnumMemberName("pending")]
    Pending,

    [JsonStringEnumMemberName("finished")]
    Finished,

    [JsonStringEnumMemberName("cancelled")]
    Cancelled,

    [JsonStringEnumMemberName("failed")]
    Failed,
}

public enum NotificationType
{
    [JsonStringEnumMemberName("default")]
    Default,

    [JsonStringEnumMemberName("schedule_change")]
    ScheduleChange,

    [JsonStringEnumMemberName("schedule_subscription")]
    ScheduleSubscription,

    [JsonStringEnumMemberName("message")]
    Message,

    [JsonStringEnumMemberName("quest")]
    Quest,

    [JsonStringEnumMemberName("broadcast")]
    Broadcast,

    [JsonStringEnumMemberName("test")]
    Test,
}

public enum DeliveryChannel
{
    Telegram,
    Vk,
    Push,
}

public enum DeliveryStatus
{
    Pending,
    Sending,
    Accepted,
    Skipped,
    Failed,
    Retry,
    Ambiguous,
}

public static class NotificationTypeRules
{
    public static readonly TimeSpan ScheduleLifetime = TimeSpan.FromMinutes(10);

    public static bool IsSchedule(this NotificationType type) =>
        type is NotificationType.ScheduleChange or NotificationType.ScheduleSubscription;

    public static bool IsTimeSensitive(this NotificationType type) =>
        type is NotificationType.ScheduleChange
            or NotificationType.ScheduleSubscription
            or NotificationType.Broadcast
            or NotificationType.Message;

    public static bool IsReplacedByLater(this NotificationType type) =>
        type is NotificationType.ScheduleChange;

    public static TimeSpan? RemainingLifetime(NotificationType type, DateTimeOffset createdAt, DateTimeOffset now) =>
        type.IsSchedule() ? ScheduleLifetime - (now - createdAt) : null;

    public static bool IsStale(NotificationType type, DateTimeOffset createdAt, DateTimeOffset now) =>
        RemainingLifetime(type, createdAt, now) is { } remaining && remaining < TimeSpan.Zero;
}

public sealed class MailingEntity
{
    public Guid Id { get; init; }

    public MailingStatus Status { get; set; } = MailingStatus.Pending;

    public Guid? ByUserId { get; init; }

    public UserEntity? ByUser { get; init; }

    public string? Body { get; set; }

    public string? RolesJson { get; set; }

    public int TotalCount { get; set; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset UpdatedAt { get; set; }
}

[Index(nameof(MailingId))]
[Index(nameof(CreatedAt))]
public sealed class NotificationEntity
{
    public Guid Id { get; init; }

    public Guid UserId { get; init; }

    public required string Title { get; init; }

    public required string Body { get; init; }

    public NotificationType Type { get; init; }

    public string? Path { get; init; }

    public Guid? MailingId { get; init; }

    public DateTimeOffset? SeenAt { get; set; }

    public Guid? EventId { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset UpdatedAt { get; set; }
}

[Index(nameof(UserId))]
[Index(nameof(Endpoint), IsUnique = true)]
public sealed class PushSubscriptionEntity
{
    public Guid Id { get; init; } = Guid.CreateVersion7();

    public Guid UserId { get; init; }

    public required string Endpoint { get; init; }

    public required string P256dh { get; init; }

    public required string Auth { get; init; }
}

[Index(nameof(NotificationId), nameof(Channel), nameof(DestinationId), IsUnique = true)]
[Index(nameof(BatchId), nameof(Channel), nameof(DueAt))]
public sealed class NotificationDeliveryEntity
{
    public Guid Id { get; init; } = Guid.CreateVersion7();

    public Guid NotificationId { get; init; }

    public DeliveryChannel Channel { get; init; }

    public Guid DestinationId { get; init; }

    public Guid BatchId { get; init; }

    public DeliveryStatus Status { get; set; } = DeliveryStatus.Pending;

    public int Attempts { get; set; }

    public DateTimeOffset? DueAt { get; set; }

    public Guid? Lease { get; set; }

    public string? LastError { get; set; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset UpdatedAt { get; set; }
}
