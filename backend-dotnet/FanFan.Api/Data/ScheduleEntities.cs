using Microsoft.EntityFrameworkCore;

namespace FanFan.Api.Data;

public enum ScheduleEntryType { Event, BlockStart }

public enum ScheduleChangeType { SetAsCurrent, Moved, Skipped, Unskipped }

public sealed class ScheduleEntryEntity
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public ScheduleEntryType Type { get; init; }
    public int SortOrder { get; set; }
    public int? Number { get; init; }
    public required string Title { get; set; }
    public int DurationSeconds { get; set; }
    public string? NominationTitle { get; set; }
    public bool IsCurrent { get; set; }
    public bool IsSkipped { get; set; }
}

public sealed class ScheduleChangeEntity
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public ScheduleChangeType Type { get; init; }
    public Guid? ChangedEventId { get; init; }
    public ScheduleEntryEntity? ChangedEvent { get; init; }
    public Guid? RelatedEntryId { get; init; }
    public ScheduleEntryEntity? RelatedEntry { get; init; }
    public Guid? UserId { get; init; }
    public UserEntity? User { get; init; }
    public Guid MailingId { get; init; } = Guid.CreateVersion7();
    public bool NextEventChanged { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
}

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
