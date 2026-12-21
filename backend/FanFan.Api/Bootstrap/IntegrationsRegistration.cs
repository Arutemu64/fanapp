using System.Threading.RateLimiting;
using FanFan.Api.Features.Auth;
using FanFan.Api.Integrations.Cosplay2;
using FanFan.Api.Integrations.Push;
using FanFan.Api.Integrations.Telegram;
using FanFan.Api.Integrations.TicketsCloud;
using FanFan.Api.Integrations.Vk;
using Microsoft.Extensions.Http.Resilience;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Polly;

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
            )
            // Authorization codes can only be redeemed once.
            .AddStandardResilienceHandler(options => options.Retry.DisableForUnsafeHttpMethods());

        var ticketsCloud = services.AddHttpClient<ITicketsCloudClient, TicketsCloudClient>();
        ticketsCloud.AddStandardResilienceHandler();
        ticketsCloud.ConfigureHttpClient(client =>
        {
            client.BaseAddress = new Uri("https://ticketscloud.com/v2/");
            // The resilience handler finishes at headers. Bound response buffering too.
            client.Timeout = TimeSpan.FromSeconds(30);
        });

        services
            .AddHttpClient<ICosplay2Client, Cosplay2Client>()
            .ConfigurePrimaryHttpMessageHandler(() =>
                new SocketsHttpHandler
                {
                    AllowAutoRedirect = false,
                    ConnectTimeout = TimeSpan.FromSeconds(10),
                }
            )
            .AddStandardResilienceHandler();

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

        services
            .AddHttpClient<ITelegramBotClient, TelegramBotClient>(client =>
            {
                client.Timeout = TimeSpan.FromSeconds(15);
            })
            .AddOutboundRateLimit("telegram-rate-limit", permitsPerSecond: 25);

        services
            .AddHttpClient<IVkCommunityClient, VkCommunityClient>(client =>
            {
                client.Timeout = TimeSpan.FromSeconds(15);
            })
            .AddOutboundRateLimit("vk-rate-limit", permitsPerSecond: 18);
    }

    private static IHttpResiliencePipelineBuilder AddOutboundRateLimit(
        this IHttpClientBuilder clientBuilder,
        string pipelineName,
        int permitsPerSecond
    ) => clientBuilder.AddResilienceHandler(pipelineName, (builder, context) =>
        {
            var limiter = new TokenBucketRateLimiter(
                new TokenBucketRateLimiterOptions
                {
                    TokenLimit = permitsPerSecond,
                    TokensPerPeriod = permitsPerSecond,
                    ReplenishmentPeriod = TimeSpan.FromSeconds(1),
                    QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                    QueueLimit = 1024,
                    AutoReplenishment = true,
                }
            );
            context.OnPipelineDisposed(() => limiter.Dispose());
            builder.AddRateLimiter(limiter);
        });
}
