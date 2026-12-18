namespace FanFan.Api.Features.Debug;

public sealed record HealthCheckOutput(string Status);

public static class DebugEndpoints
{
    public static IEndpointRouteBuilder MapDebugEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/debug").WithTags("Debug");

        group
            .MapGet("/health", () => TypedResults.Ok(new HealthCheckOutput("healthy")))
            .WithName("health_check")
            .WithSummary("Health Check")
            .AllowAnonymous();

        return endpoints;
    }
}
