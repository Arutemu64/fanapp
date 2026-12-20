using FanFan.Api.Configuration;

namespace FanFan.Api.Features.Settings;

public static class PublicDeploymentBuilder
{
    public static PublicDeploymentResponse Build(
        FanFanOptions options,
        string baseDirectory,
        ILogger? logger = null
    )
    {
        var telegramEnabled = options.Bot.NotificationsReady;
        var vkEnabled = options.Vk.NotificationsReady;
        var vapidPublicKey = VapidKeyReader.TryLoadPublicKey(options.Push, baseDirectory, logger);

        return new PublicDeploymentResponse(
            Timezone: options.Timezone,
            Notifications: new PublicNotificationsResponse(
                VapidPublicKey: vapidPublicKey,
                TelegramEnabled: telegramEnabled,
                TelegramBotUsername: telegramEnabled ? options.Bot.Username : null,
                VkEnabled: vkEnabled,
                VkGroupId: vkEnabled ? options.Vk.GroupId : null
            )
        );
    }
}
