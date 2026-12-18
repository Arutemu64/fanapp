namespace FanFan.Api.Data;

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
