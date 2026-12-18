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

public sealed record NotificationDto(
    Guid Id,
    string Title,
    string Body,
    NotificationType Type,
    string? Path,
    Guid? MailingId,
    DateTimeOffset CreatedAt,
    DateTimeOffset? SeenAt);

public sealed record ListUserNotificationsOutput(
    IReadOnlyList<NotificationDto> Notifications,
    string? NextCursor);

public sealed record UnreadNotificationsCountOutput(int Count);

public sealed class MarkNotificationsReadInput : IInputModel
{
    [MaxLength(NotificationLimits.MarkReadMaxItems)]
    public required List<Guid> NotificationIds { get; init; }
}

public sealed class SendBroadcastInput : IInputModel, IValidatableObject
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
            yield return new ValidationResult("mailing_id must be a UUIDv7.", [nameof(MailingId)]);
        }

        if (Body.Length > NotificationLimits.BroadcastBodyMaxLength)
        {
            yield return new ValidationResult("body exceeds UTF-16 length limit.", [nameof(Body)]);
        }
    }
}

public sealed record SendBroadcastOutput(Guid MailingId);

public sealed record MailingDto(
    Guid Id,
    MailingStatus Status,
    UserRefDto? CreatedBy,
    string? Body,
    IReadOnlyList<UserRole> Roles,
    int TotalCount,
    DateTimeOffset CreatedAt);

public sealed record ListBroadcastsOutput(
    IReadOnlyList<MailingDto> Mailings,
    string? NextCursor);

public sealed class CreatePushSubscriptionInput : IInputModel
{
    [Required, MaxLength(NotificationLimits.PushEndpointMaxLength)]
    public required string Endpoint { get; init; }

    [Required, MaxLength(NotificationLimits.PushKeyMaxLength)]
    public required string P256dh { get; init; }

    [Required, MaxLength(NotificationLimits.PushKeyMaxLength)]
    public required string Auth { get; init; }
}

public sealed class CheckPushSubscriptionInput : IInputModel
{
    [Required, MaxLength(NotificationLimits.PushEndpointMaxLength)]
    public required string Endpoint { get; init; }
}

public sealed record CheckPushSubscriptionOutput(bool Subscribed);

public sealed class DeletePushSubscriptionInput : IInputModel
{
    [Required, MaxLength(NotificationLimits.PushEndpointMaxLength)]
    public required string Endpoint { get; init; }
}
