using System.Net;
using FanFan.Api.Common;
using FanFan.Api.Configuration;
using FanFan.Api.Features.Debug;
using FanFan.Api.Features.Settings;
using FanFan.Api.Middleware;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Options;

namespace FanFan.Api.Bootstrap;

internal static class WebRegistration
{
    public static void AddFanFanWeb(this IServiceCollection services)
    {
        services
            .AddHealthChecks()
            .AddCheck<DatabaseReadiness>("festival-settings", timeout: TimeSpan.FromSeconds(3));
        services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = true);
        services.AddValidation();
        services.AddExceptionHandler<ApiExceptionHandler>();
        services.AddExceptionHandler(options =>
            options.SuppressDiagnosticsCallback = context =>
                ApiExceptionHandler.ShouldSuppressDiagnostics(context.Exception)
        );
        services.AddProblemDetails(options =>
            options.CustomizeProblemDetails = ProblemResponseWriter.Customize
        );
        services.ConfigureHttpJsonOptions(options =>
            FanFanJson.Configure(options.SerializerOptions, strictHttp: true)
        );
        services.AddSingleton(sp =>
        {
            var options = sp.GetRequiredService<IOptions<FanFanOptions>>().Value;
            var logger = sp.GetRequiredService<ILoggerFactory>().CreateLogger("FanFan.Deployment");
            var baseDirectory = sp.GetRequiredService<IHostEnvironment>().ContentRootPath;
            return PublicDeploymentBuilder.Build(options, baseDirectory, logger);
        });
        services
            .AddOptions<ForwardedHeadersOptions>()
            .Configure<IOptions<FanFanOptions>>(
                (forwarded, fanFanOptions) =>
                {
                    forwarded.ForwardedHeaders =
                        ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
                    forwarded.ForwardLimit = 1;
                    foreach (
                        var rawProxy in fanFanOptions.Value.Web.TrustedProxies.Where(p =>
                            !string.IsNullOrWhiteSpace(p)
                        )
                    )
                    {
                        var trimmed = rawProxy.Trim();
                        if (IPAddress.TryParse(trimmed, out var ip))
                        {
                            forwarded.KnownProxies.Add(ip);
                        }
                        else if (System.Net.IPNetwork.TryParse(trimmed, out var network))
                        {
                            forwarded.KnownIPNetworks.Add(network);
                        }
                    }
                }
            );
        services.AddCors();
        services
            .AddOptions<CorsOptions>()
            .Configure<IOptions<FanFanOptions>>(
                (cors, fanFanOptions) =>
                {
                    var origins = fanFanOptions.Value.Web.GetCorsOrigins().ToArray();
                    cors.AddDefaultPolicy(policy =>
                    {
                        policy
                            .WithOrigins(origins)
                            .AllowAnyHeader()
                            .AllowAnyMethod()
                            .AllowCredentials();
                    });
                }
            );
    }
}
