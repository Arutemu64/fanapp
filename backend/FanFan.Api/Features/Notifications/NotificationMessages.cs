using FanFan.Api.Common;
using FanFan.Api.Data;

namespace FanFan.Api.Features.Notifications;

public sealed record NewNotificationItem(
    Guid Id,
    Guid UserId,
    string Title,
    string Body,
    NotificationType Type,
    string? Path,
    Guid? MailingId,
    Guid? EventId = null,
    Guid? CurrentEventId = null
);

public sealed record CreateNotificationCommand(NewNotificationItem Notification);

public sealed record ProcessBroadcastCommand(
    Guid MailingId,
    string Body,
    IReadOnlyList<UserRole> Roles
);

public sealed record CancelMailingCommand(Guid MailingId);

public sealed record DeliverBatchCommand(Guid BatchId, DeliveryChannel Channel);

public sealed record RecoverDueDeliveries;
