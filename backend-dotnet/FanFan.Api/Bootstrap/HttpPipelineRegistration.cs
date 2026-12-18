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
        app.UseCors();
        app.UseMiddleware<RequestSizeLimitMiddleware>();
        app.UseMiddleware<ProblemExceptionMiddleware>();
        app.UseStatusCodePages(async statusContext =>
        {
            var httpContext = statusContext.HttpContext;
            if (httpContext.Response.HasStarted)
            {
                return;
            }

            await ProblemResponseWriter.WriteAsync(
                httpContext,
                httpContext.Response.StatusCode,
                ErrorCodes.HttpError,
                cancellationToken: httpContext.RequestAborted
            );
        });

        app.Use(
            async (context, next) =>
            {
                var request = context.Request;
                if (
                    !HttpMethods.IsGet(request.Method)
                    && !HttpMethods.IsHead(request.Method)
                    && request.Headers.Origin is { Count: > 0 } origin
                )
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
