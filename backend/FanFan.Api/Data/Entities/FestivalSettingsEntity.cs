namespace FanFan.Api.Data;

/// <summary>
/// Singleton festival configuration row (id = 1).
/// </summary>
public sealed class FestivalSettingsEntity
{
    public const int SingletonId = 1;

    public int Id { get; set; } = SingletonId;

    public required DateTimeOffset FestivalStartsAt { get; set; }

    public required DateTimeOffset FestivalEndsAt { get; set; }

    public DateTimeOffset? VotingStartsAt { get; set; }

    public DateTimeOffset? VotingEndsAt { get; set; }

    public bool FestEngineEnabled { get; set; } = true;

    public bool QuestEnabled { get; set; }

    public int QuestMaxAward { get; set; } = 100;

    public int QuestCancelWindowMinutes { get; set; } = 15;

    public int ScheduleChangeoverSeconds { get; set; } = 30;

    public int AnnouncementCooldownSeconds { get; set; } = 10;

    public string TcloudEventRolesJson { get; set; } = "{}";

    public required DateTimeOffset UpdatedAt { get; set; }
}
