using FanFan.Api.Common;
using FanFan.Api.Data;

namespace FanFan.Api.Features.Sync;

public static class SyncEndpoints
{
    public static IEndpointRouteBuilder MapSyncEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var sync = endpoints
            .MapGroup("/sync")
            .WithTags("Sync")
            .RequireAuthorization(AuthorizationPolicies.SyncRun);

        sync.MapGet("/sources", async (SyncService service, CancellationToken ct) =>
                TypedResults.Ok(await service.ListSourcesAsync(ct))
            )
            .WithName("ListSyncSources")
            .WithSummary("List sync sources with recent runs")
            .WithDescription(
                "Returns every vendor sync source, whether it is configured, its last success and up to ten recent runs."
            );

        sync.MapGet("/runs/{id:guid}", async (Guid id, SyncService service, CancellationToken ct) =>
                TypedResults.Ok(await service.GetRunAsync(id, ct))
            )
            .ProducesProblem(StatusCodes.Status404NotFound)
            .WithName("GetSyncRun")
            .WithSummary("Get a sync run by ID");

        sync.MapPost(
                "/{source}",
                async (
                    string source,
                    Guid? requestId,
                    HttpResponse response,
                    SyncService service,
                    CancellationToken ct
                ) =>
                {
                    var parsed = ParseSource(source);
                    var run = await service.RequestSyncAsync(parsed, requestId, ct);
                    response.Headers.RetryAfter = "5";
                    return TypedResults.Accepted($"/api/sync/runs/{run.Id}", run);
                }
            )
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("RequestSync")
            .WithSummary("Request a sync")
            .WithDescription(
                "Reuse requestId when retrying the same request to receive the original run."
            );

        return endpoints;
    }

    private static SyncSource ParseSource(string raw)
    {
        if (SyncSourcesCatalog.TryParse(raw, out var source))
        {
            return source;
        }

        throw new InputValidationException("source", "Expected 'cosplay2' or 'tcloud'.");
    }
}
