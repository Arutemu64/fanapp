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

public sealed record ListUserNotificationsResponse(
    IReadOnlyList<NotificationResponse> Notifications,
    string? NextCursor
);

public sealed record UnreadNotificationsCountResponse(int Count);

public sealed record MarkNotificationsReadRequest : IInputModel
{
    [MaxLength(NotificationLimits.MarkReadMaxItems)]
    public required List<Guid> NotificationIds { get; init; }
}

public sealed record SendBroadcastRequest : IInputModel, IValidatableObject
{
    public required Guid MailingId { get; init; }

    [Required, MinLength(1), MaxLength(NotificationLimits.BroadcastBodyMaxLength)]
    public required string Body { get; init; }

    [MinLength(1)]
    public required List<UserRole> Roles { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (MailingId.Version != 7)
        {
            yield return new ValidationResult("mailingId must be a UUIDv7.", [nameof(MailingId)]);
        }

        if (Body.Length > NotificationLimits.BroadcastBodyMaxLength)
        {
            yield return new ValidationResult("body exceeds UTF-16 length limit.", [nameof(Body)]);
        }
    }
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

public sealed record CreatePushSubscriptionRequest : IInputModel
{
    [Required, MaxLength(NotificationLimits.PushEndpointMaxLength)]
    public required string Endpoint { get; init; }

    [Required, MaxLength(NotificationLimits.PushKeyMaxLength)]
    public required string P256dh { get; init; }

    [Required, MaxLength(NotificationLimits.PushKeyMaxLength)]
    public required string Auth { get; init; }
}

public sealed record CheckPushSubscriptionRequest : IInputModel
{
    [Required, MaxLength(NotificationLimits.PushEndpointMaxLength)]
    public required string Endpoint { get; init; }
}

public sealed record CheckPushSubscriptionResponse(bool Subscribed);

public sealed record DeletePushSubscriptionRequest : IInputModel
{
    [Required, MaxLength(NotificationLimits.PushEndpointMaxLength)]
    public required string Endpoint { get; init; }
}
