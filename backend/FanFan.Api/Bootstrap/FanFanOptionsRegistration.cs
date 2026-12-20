using FanFan.Api.Configuration;
using Microsoft.Extensions.Options;

namespace FanFan.Api.Bootstrap;

public static class FanFanOptionsRegistration
{
    public static void AddFanFanOptions(
        this IServiceCollection services,
        IConfiguration configuration
    )
    {
        services.AddOptions<DatabaseOptions>().BindConfiguration("Database").ValidateOnStart();
        services.AddSingleton<IValidateOptions<DatabaseOptions>, DatabaseOptionsValidator>();

        services.AddOptions<FanFanOptions>().Bind(configuration).ValidateOnStart();
        services.AddSingleton<IValidateOptions<FanFanOptions>, FanFanOptionsValidator>();
    }
}
