using Microsoft.EntityFrameworkCore;

namespace FanFan.Api.Data;

[Index(nameof(Barcode), IsUnique = true)]
[Index(nameof(IssuedByUserId))]
[Index(nameof(UsedByUserId), IsUnique = true)]
[Index(nameof(TicketscloudTicketId))]
[Index(nameof(TicketscloudOrderId), nameof(TicketscloudTicketId), IsUnique = true)]
[Index(nameof(BatchId))]
[Index(nameof(CreatedAt), nameof(Id))]
public sealed class TicketEntity
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public required string Barcode { get; set; }

    public string Role { get; set; } = "visitor";

    public Guid? IssuedByUserId { get; set; }

    public Guid? UsedByUserId { get; set; }

    public UserEntity? UsedByUser { get; set; }

    public string? TicketscloudTicketId { get; set; }

    public string? TicketscloudOrderId { get; set; }

    public DateTimeOffset? RevokedAt { get; set; }

    public Guid? BatchId { get; set; }

    public TicketBatchEntity? Batch { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}
