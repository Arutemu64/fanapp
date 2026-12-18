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
        services
            .AddOptions<DatabaseOptions>()
            .BindConfiguration("Database")
            .Validate(
                db => !string.IsNullOrWhiteSpace(db.Password),
                "Database:Password is required."
            )
            .Validate(db => !string.IsNullOrWhiteSpace(db.Name), "Database:Name is required.")
            .Validate(db => db.Port is >= 1 and <= 65535, "Invalid Database:Port.")
            .ValidateOnStart();

        services.AddOptions<FanFanOptions>().Bind(configuration).ValidateOnStart();
        services.AddSingleton<IValidateOptions<FanFanOptions>, FanFanOptionsValidator>();
    }
}
