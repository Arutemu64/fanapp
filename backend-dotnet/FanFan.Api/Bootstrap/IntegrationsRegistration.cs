using FanFan.Api.Features.Auth;
using FanFan.Api.Integrations.Cosplay2;
using FanFan.Api.Integrations.Push;
using FanFan.Api.Integrations.Telegram;
using FanFan.Api.Integrations.TicketsCloud;
using FanFan.Api.Integrations.Vk;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace FanFan.Api.Bootstrap;

internal static class IntegrationsRegistration
{
    public static void AddFanFanIntegrations(this IServiceCollection services)
    {
        services.AddSingleton<ICodeDelivery, CodeDelivery>();
        services.AddSingleton<IConfigurationManager<OpenIdConnectConfiguration>>(
            new ConfigurationManager<OpenIdConnectConfiguration>(
                "https://oauth.telegram.org/.well-known/openid-configuration",
                new OpenIdConnectConfigurationRetriever()
            )
        );
        services
            .AddHttpClient<ISocialProviders, SocialProviders>()
            .ConfigurePrimaryHttpMessageHandler(() =>
                new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }
            );

        services.AddHttpClient<ITicketsCloudClient, TicketsCloudClient>(client =>
        {
            client.BaseAddress = new Uri("https://ticketscloud.com/v2/");
            client.Timeout = TimeSpan.FromSeconds(30);
        });
        services
            .AddHttpClient<ICosplay2Client, Cosplay2Client>(client =>
            {
                client.Timeout = TimeSpan.FromSeconds(30);
            })
            .ConfigurePrimaryHttpMessageHandler(() =>
                new SocketsHttpHandler
                {
                    AllowAutoRedirect = false,
                    ConnectTimeout = TimeSpan.FromSeconds(10),
                }
            );
        services
            .AddHttpClient<IWebPushClient, WebPushClient>(client =>
            {
                client.Timeout = TimeSpan.FromSeconds(30);
            })
            .ConfigurePrimaryHttpMessageHandler(() =>
                new SocketsHttpHandler
                {
                    AllowAutoRedirect = false,
                    UseCookies = false,
                    ConnectTimeout = TimeSpan.FromSeconds(10),
                    ConnectCallback = WebPushClient.ConnectToPublicAddressAsync,
                }
            );
        services.AddSingleton<TelegramSendLimiter>();
        services.AddHttpClient<ITelegramBotClient, TelegramBotClient>(client =>
        {
            client.Timeout = TimeSpan.FromSeconds(15);
        });
        services.AddSingleton<VkSendLimiter>();
        services.AddHttpClient<IVkCommunityClient, VkCommunityClient>(client =>
        {
            client.Timeout = TimeSpan.FromSeconds(15);
        });
    }
}
