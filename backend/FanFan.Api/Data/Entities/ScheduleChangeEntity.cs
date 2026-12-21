namespace FanFan.Api.Data;

public sealed class ScheduleChangeEntity
{
    public Guid Id { get; init; } = Guid.CreateVersion7();
    public ScheduleChangeType Type { get; init; }
    public Guid? ChangedEventId { get; init; }
    public ScheduleEntryEntity? ChangedEvent { get; init; }
    public Guid? RelatedEntryId { get; init; }
    public ScheduleEntryEntity? RelatedEntry { get; init; }
    public ScheduleChangeOrigin Origin { get; init; }
    public Guid? UserId { get; init; }
    public UserEntity? User { get; init; }
    public Guid MailingId { get; init; } = Guid.CreateVersion7();
    public bool NextEventChanged { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
}
