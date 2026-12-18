using FanFan.Api.Configuration;

namespace FanFan.Api.Features.Settings;

public static class PublicDeploymentBuilder
{
    public static PublicDeploymentDto Build(
        FanFanOptions options,
        string baseDirectory,
        ILogger? logger = null
    )
    {
        var telegramEnabled = options.Bot.NotificationsReady;
        var vkEnabled = options.Vk.NotificationsReady;
        var vapidPublicKey = VapidKeyReader.TryLoadPublicKey(options.Push, baseDirectory, logger);

        return new PublicDeploymentDto(
            Timezone: options.Timezone,
            Notifications: new PublicNotificationsDto(
                VapidPublicKey: vapidPublicKey,
                TelegramEnabled: telegramEnabled,
                TelegramBotUsername: telegramEnabled ? options.Bot.Username : null,
                VkEnabled: vkEnabled,
                VkGroupId: vkEnabled ? options.Vk.GroupId : null
            )
        );
    }
}
