using FanFan.Api.Common;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace FanFan.Api.Features.Debug;

public sealed record HealthCheckResponse(string Status);

public static class DebugEndpoints
{
    public static IEndpointRouteBuilder MapDebugEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/debug").WithTags("Debug");

        group
            .MapGet(
                "/health",
                async Task<Results<Ok<HealthCheckResponse>, ProblemHttpResult>> (
                    HealthCheckService healthChecks,
                    CancellationToken ct
                ) =>
                {
                    var report = await healthChecks.CheckHealthAsync(ct);
                    var healthy = report.Status == HealthStatus.Healthy;
                    var output = new HealthCheckResponse(healthy ? "healthy" : "unhealthy");
                    return healthy
                        ? TypedResults.Ok(output)
                        : TypedResults.Problem(
                            statusCode: StatusCodes.Status503ServiceUnavailable,
                            extensions: new Dictionary<string, object?>(StringComparer.Ordinal)
                            {
                                ["code"] = ErrorCodes.HttpError,
                            }
                        );
                }
            )
            .WithName("HealthCheck")
            .WithSummary("Health Check")
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .AllowAnonymous();

        return endpoints;
    }
}
