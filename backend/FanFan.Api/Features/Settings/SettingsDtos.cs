using System.ComponentModel.DataAnnotations;
using FanFan.Api.Common;

namespace FanFan.Api.Features.Settings;

public sealed record PublicNotificationsResponse(
    string? VapidPublicKey,
    bool TelegramEnabled,
    string? TelegramBotUsername,
    bool VkEnabled,
    int? VkGroupId
);

public sealed record PublicDeploymentResponse(
    string Timezone,
    IReadOnlyList<SocialProvider> SocialProviders,
    PublicNotificationsResponse Notifications
);

[System.ComponentModel.ImmutableObject(true)]
public sealed record PublicConfigResponse(
    DateTimeOffset FestivalStartsAt,
    DateTimeOffset FestivalEndsAt,
    bool QuestEnabled,
    int QuestMaxAward,
    int ScheduleChangeoverSeconds,
    PublicDeploymentResponse Deployment
);

public sealed record AppSettingsResponse(
    DateTimeOffset FestivalStartsAt,
    DateTimeOffset FestivalEndsAt,
    bool QuestEnabled,
    bool FestEngineEnabled,
    [property: Range(1, int.MaxValue)] int QuestMaxAward,
    [property: Range(0, int.MaxValue)] int QuestCancelWindowMinutes
);

public sealed record UpdateAppSettingsRequest : IInputModel
{
    public PatchField<DateTimeOffset> FestivalStartsAt { get; init; }

    public PatchField<DateTimeOffset> FestivalEndsAt { get; init; }

    public PatchField<bool> FestEngineEnabled { get; init; }

    public PatchField<bool> QuestEnabled { get; init; }

    [Range(1, 10_000)]
    public PatchField<int> QuestMaxAward { get; init; }

    [Range(0, 1440)]
    public PatchField<int> QuestCancelWindowMinutes { get; init; }
}
