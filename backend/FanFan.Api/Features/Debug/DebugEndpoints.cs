using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace FanFan.Api.Features.Debug;

/// <summary>Application health check status payload.</summary>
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
                    return report.Status == HealthStatus.Healthy
                        ? TypedResults.Ok(new HealthCheckResponse("healthy"))
                        : TypedResults.Problem(statusCode: StatusCodes.Status503ServiceUnavailable);
                }
            )
            .WithName("HealthCheck")
            .WithSummary("Health Check")
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .AllowAnonymous();

        return endpoints;
    }
}
