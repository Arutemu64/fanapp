using System.ComponentModel.DataAnnotations;
using FanFan.Api.Common;
using FanFan.Api.Data;

namespace FanFan.Api.Features.Notifications;

public static class NotificationLimits
{
    public const int BroadcastBodyMaxLength = 500;
    public const int MarkReadMaxItems = 500;
    public const int PushEndpointMaxLength = 2048;
    public const int PushKeyMaxLength = 256;
}

/// <summary>Single notification delivered to the authenticated user.</summary>
public sealed record NotificationResponse(
    Guid Id,
    string Title,
    string Body,
    NotificationType Type,
    string? Path,
    Guid? MailingId,
    DateTimeOffset CreatedAt,
    DateTimeOffset? SeenAt
);

/// <summary>Keyset-paginated list of user notifications.</summary>
public sealed record ListUserNotificationsResponse(
    IReadOnlyList<NotificationResponse> Notifications,
    string? NextCursor
);

/// <summary>Unread notification count for the authenticated user.</summary>
public sealed record UnreadNotificationsCountResponse(int Count);

/// <summary>Payload for marking specific notifications as read.</summary>
public sealed record MarkNotificationsReadRequest
{
    [MaxLength(NotificationLimits.MarkReadMaxItems)]
    public required List<Guid> NotificationIds { get; init; }
}

/// <summary>Payload for sending an organizer broadcast mailing.</summary>
public sealed record SendBroadcastRequest
{
    [UuidV7]
    public required Guid MailingId { get; init; }

    [Required, MinLength(1), MaxLength(NotificationLimits.BroadcastBodyMaxLength)]
    public required string Body { get; init; }

    [MinLength(1)]
    public required List<UserRole> Roles { get; init; }
}

public sealed record SendBroadcastResponse(Guid MailingId);

public sealed record MailingResponse(
    Guid Id,
    MailingStatus Status,
    UserRefResponse? CreatedBy,
    string? Body,
    IReadOnlyList<UserRole> Roles,
    int TotalCount,
    DateTimeOffset CreatedAt
);

public sealed record ListBroadcastsResponse(
    IReadOnlyList<MailingResponse> Mailings,
    string? NextCursor
);

/// <summary>Payload for registering a Web Push subscription.</summary>
public sealed record CreatePushSubscriptionRequest
{
    [Required, MaxLength(NotificationLimits.PushEndpointMaxLength)]
    public required string Endpoint { get; init; }

    [Required, MaxLength(NotificationLimits.PushKeyMaxLength)]
    public required string P256dh { get; init; }

    [Required, MaxLength(NotificationLimits.PushKeyMaxLength)]
    public required string Auth { get; init; }
}

/// <summary>Payload for checking whether a Web Push endpoint is subscribed.</summary>
public sealed record CheckPushSubscriptionRequest
{
    [Required, MaxLength(NotificationLimits.PushEndpointMaxLength)]
    public required string Endpoint { get; init; }
}

public sealed record CheckPushSubscriptionResponse(bool Subscribed);

/// <summary>Payload for removing a Web Push subscription.</summary>
public sealed record DeletePushSubscriptionRequest
{
    [Required, MaxLength(NotificationLimits.PushEndpointMaxLength)]
    public required string Endpoint { get; init; }
}
