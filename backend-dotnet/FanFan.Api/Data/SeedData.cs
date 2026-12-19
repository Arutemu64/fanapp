namespace FanFan.Api.Data;

internal static class SeedData
{
    public static readonly DateTimeOffset Timestamp = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    // Keep the original migration baseline fixed. Organizers set later dates through PATCH /settings.
    public static FestivalSettingsEntity CreateFestivalSettings() =>
        new()
        {
            FestivalStartsAt = new DateTimeOffset(2027, 3, 13, 8, 30, 0, TimeSpan.Zero),
            FestivalEndsAt = new DateTimeOffset(2027, 3, 13, 16, 30, 0, TimeSpan.Zero),
            UpdatedAt = Timestamp,
        };
}
