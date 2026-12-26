using Microsoft.EntityFrameworkCore;

namespace FanFan.Api.Data;

[Index(nameof(ByUserId))]
public sealed class SyncRunEntity
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public SyncSource Source { get; set; }

    public SyncRunStatus Status { get; set; } = SyncRunStatus.Pending;

    public SyncTrigger? Trigger { get; set; }

    public int? NewTickets { get; set; }

    public int? RevokedTickets { get; set; }

    public Guid? ByUserId { get; set; }

    public DateTimeOffset? StartedAt { get; set; }

    public DateTimeOffset? FinishedAt { get; set; }

    public string? Result { get; set; }

    public string? Error { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}
