using Microsoft.EntityFrameworkCore;

namespace FanFan.Api.Data;

[Index(nameof(UserId), nameof(EventId), IsUnique = true)]
public sealed class ScheduleSubscriptionEntity
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public Guid UserId { get; init; }
    public Guid EventId { get; init; }
    public ScheduleEntryEntity Event { get; init; } = null!;
    public int LeadMinutes { get; init; }
    public Guid? RemindedByChangeId { get; set; }
}
