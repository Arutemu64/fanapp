using FanFan.Api.Common;

namespace FanFan.Api.Features.Settings;

/// <summary>Public notification channel availability and identifiers.</summary>
public sealed record PublicNotificationsResponse(
    string? VapidPublicKey,
    bool TelegramEnabled,
    string? TelegramBotUsername,
    bool VkEnabled,
    int? VkGroupId
);

/// <summary>Public deployment configuration needed before login.</summary>
public sealed record PublicDeploymentResponse(
    string Timezone,
    IReadOnlyList<SocialProvider> SocialProviders,
    PublicNotificationsResponse Notifications
);

/// <summary>Public festival configuration exposed to all visitors.</summary>
[System.ComponentModel.ImmutableObject(true)]
public sealed record PublicConfigResponse(
    DateTimeOffset FestivalStartsAt,
    DateTimeOffset FestivalEndsAt,
    bool QuestEnabled,
    int QuestMaxAward,
    int ScheduleChangeoverSeconds,
    PublicDeploymentResponse Deployment
);

/// <summary>Organizer-managed festival settings.</summary>
public sealed record AppSettingsResponse(
    DateTimeOffset FestivalStartsAt,
    DateTimeOffset FestivalEndsAt,
    bool QuestEnabled,
    bool FestEngineEnabled,
    int QuestMaxAward,
    int QuestCancelWindowMinutes
);

/// <summary>JSON Merge Patch payload for updating organizer festival settings.</summary>
public sealed record UpdateAppSettingsRequest
{
    public PatchField<DateTimeOffset> FestivalStartsAt { get; init; }

    public PatchField<DateTimeOffset> FestivalEndsAt { get; init; }

    public PatchField<bool> FestEngineEnabled { get; init; }

    public PatchField<bool> QuestEnabled { get; init; }

    [PatchRange(1, 10_000)]
    public PatchField<int> QuestMaxAward { get; init; }

    [PatchRange(0, 1440)]
    public PatchField<int> QuestCancelWindowMinutes { get; init; }
}
