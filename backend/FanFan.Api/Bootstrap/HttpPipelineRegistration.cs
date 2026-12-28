using FanFan.Api.Common;
using FanFan.Api.Configuration;
using Microsoft.Extensions.Options;

namespace FanFan.Api.Bootstrap;

internal static class HttpPipelineRegistration
{
    public static void UseFanFanHttpPipeline(this WebApplication app)
    {
        app.UseForwardedHeaders();
        app.UseMiddleware<RequestContextMiddleware>();
        app.UseMiddleware<ResponseHardeningMiddleware>();
        app.UseBundledSpa();
        app.UseCors();
        app.UseExceptionHandler();
        app.UseStatusCodePages();
        app.UseMiddleware<RequestSizeLimitMiddleware>();

        app.Use(
            async (context, next) =>
            {
                var request = context.Request;
                if (
                    HttpMethods.IsGet(request.Method)
                    || HttpMethods.IsHead(request.Method)
                    || HttpMethods.IsOptions(request.Method)
                    || request.Path.StartsWithSegments(
                        "/webhooks",
                        StringComparison.OrdinalIgnoreCase
                    )
                )
                {
                    await next(context);
                    return;
                }

                // HTML forms cannot set this header. Cross-origin fetch must pass credentialed CORS.
                if (request.Headers["X-FanFan-Client"] != "web")
                {
                    throw new AccessDeniedException();
                }
                if (request.Headers.Origin is { Count: > 0 } origin)
                {
                    var web = context
                        .RequestServices.GetRequiredService<IOptions<FanFanOptions>>()
                        .Value.Web;
                    if (
                        !web.GetCorsOrigins()
                            .Contains(origin.ToString(), StringComparer.OrdinalIgnoreCase)
                    )
                    {
                        throw new AccessDeniedException();
                    }
                }

                await next(context);
            }
        );

        app.UseAuthentication();
        app.UseMiddleware<ExpectedUserIdMiddleware>();
        app.UseAuthorization();
    }
}
