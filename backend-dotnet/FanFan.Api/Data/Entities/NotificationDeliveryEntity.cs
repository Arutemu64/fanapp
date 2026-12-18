using Microsoft.EntityFrameworkCore;

namespace FanFan.Api.Data;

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
