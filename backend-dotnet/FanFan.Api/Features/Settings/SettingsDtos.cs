using System.ComponentModel.DataAnnotations;
using FanFan.Api.Common;

namespace FanFan.Api.Features.Settings;

public sealed record PublicNotificationsDto(
    string? VapidPublicKey,
    bool TelegramEnabled,
    string? TelegramBotUsername,
    bool VkEnabled,
    int? VkGroupId);

public sealed record PublicDeploymentDto(
    string Timezone,
    PublicNotificationsDto Notifications);

public sealed record PublicConfigDto(
    DateTimeOffset FestivalStartsAt,
    DateTimeOffset FestivalEndsAt,
    bool QuestEnabled,
    int QuestMaxAward,
    int ScheduleChangeoverSeconds,
    PublicDeploymentDto Deployment);

public sealed record AppSettingsDto(
    DateTimeOffset FestivalStartsAt,
    DateTimeOffset FestivalEndsAt,
    bool QuestEnabled,
    [property: Range(1, int.MaxValue)] int QuestMaxAward,
    [property: Range(0, int.MaxValue)] int QuestCancelWindowMinutes);

public sealed class UpdateAppSettingsInput : IInputModel
{
    public PatchField<DateTimeOffset> FestivalStartsAt { get; init; }

    public PatchField<DateTimeOffset> FestivalEndsAt { get; init; }

    public PatchField<bool> QuestEnabled { get; init; }

    [Range(1, 10_000)]
    public PatchField<int> QuestMaxAward { get; init; }

    [Range(0, 1440)]
    public PatchField<int> QuestCancelWindowMinutes { get; init; }
}
