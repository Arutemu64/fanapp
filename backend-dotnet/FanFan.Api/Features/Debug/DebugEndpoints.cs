using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace FanFan.Api.Features.Debug;

public sealed record HealthCheckOutput(string Status);

public static class DebugEndpoints
{
    public static IEndpointRouteBuilder MapDebugEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/debug").WithTags("Debug");

        group
            .MapGet("/health", async (HealthCheckService healthChecks, CancellationToken ct) =>
            {
                var report = await healthChecks.CheckHealthAsync(ct);
                var healthy = report.Status == HealthStatus.Healthy;
                var output = new HealthCheckOutput(healthy ? "healthy" : "unhealthy");
                return healthy
                    ? Results.Ok(output)
                    : Results.Json(output, statusCode: StatusCodes.Status503ServiceUnavailable);
            })
            .WithName("health_check")
            .WithSummary("Health Check")
            .Produces<HealthCheckOutput>(StatusCodes.Status200OK)
            .AllowAnonymous();

        return endpoints;
    }
}
