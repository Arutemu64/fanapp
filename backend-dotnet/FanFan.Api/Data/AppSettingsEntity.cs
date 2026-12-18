namespace FanFan.Api.Data;

/// <summary>
/// Singleton festival configuration row (id = 1).
/// </summary>
public sealed class AppSettingsEntity
{
    public const int SingletonId = 1;

    public static readonly DateTimeOffset DefaultFestivalStartsAt = new(
        2027,
        3,
        13,
        11,
        30,
        0,
        TimeSpan.FromHours(3)
    );

    public static readonly DateTimeOffset DefaultFestivalEndsAt = new(
        2027,
        3,
        13,
        19,
        30,
        0,
        TimeSpan.FromHours(3)
    );

    public static readonly DateTimeOffset SeedUpdatedAt = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public int Id { get; set; } = SingletonId;

    public DateTimeOffset FestivalStartsAt { get; set; } =
        DefaultFestivalStartsAt.ToUniversalTime();

    public DateTimeOffset FestivalEndsAt { get; set; } = DefaultFestivalEndsAt.ToUniversalTime();

    public DateTimeOffset? VotingStartsAt { get; set; }

    public DateTimeOffset? VotingEndsAt { get; set; }

    public bool QuestEnabled { get; set; }

    public int QuestMaxAward { get; set; } = 100;

    public int QuestCancelWindowMinutes { get; set; } = 15;

    public int ScheduleChangeoverSeconds { get; set; } = 30;

    public int AnnouncementCooldownSeconds { get; set; } = 10;

    public string TcloudEventRolesJson { get; set; } = "{}";

    public DateTimeOffset UpdatedAt { get; set; } = SeedUpdatedAt;
}
