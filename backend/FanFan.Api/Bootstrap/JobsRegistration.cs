using FanFan.Api.Data;
using FanFan.Api.Features.Realtime;
using FanFan.Api.Jobs;
using Wolverine;

namespace FanFan.Api.Bootstrap;

internal static class JobsRegistration
{
    public static void AddFanFanJobs(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddHostedService<DatabaseInitializer>();
        services.AddSingleton<LiveEventStreams>();
        services.AddSingleton<NotificationBatchDispatcher>();
        services.AddHostedService<LiveEvents>();
        services.AddWolverine(options => BackgroundJobs.Configure(options, configuration));
    }
}
