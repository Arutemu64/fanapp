using FanFan.Api.Common;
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

        var providers = new List<SocialProvider>();
        foreach (var wire in options.Web.DeduplicatedOAuthProviders())
        {
            if (SocialProvidersCatalog.TryParse(wire, out var provider))
            {
                providers.Add(provider);
            }
        }

        return new PublicDeploymentResponse(
            Timezone: options.Timezone,
            SocialProviders: providers.AsReadOnly(),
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
