using Microsoft.EntityFrameworkCore;

namespace FanFan.Api.Data;

[Index(nameof(IssuedByUserId))]
public sealed class TicketBatchEntity
{
    public Guid Id { get; set; }

    public required string Role { get; set; }

    public int Amount { get; set; }

    public Guid? IssuedByUserId { get; set; }

    public List<TicketEntity> Tickets { get; } = [];
}
