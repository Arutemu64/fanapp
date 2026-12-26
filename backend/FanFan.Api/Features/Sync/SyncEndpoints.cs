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
            .WithSummary("List sync sources with their last run")
            .WithDescription(
                "Returns every vendor sync source, whether it is configured, and its most recent run."
            );

        sync.MapPost(
                "/{source}",
                async (string source, SyncService service, CancellationToken ct) =>
                {
                    var parsed = ParseSource(source);
                    var run = await service.RequestSyncAsync(parsed, ct);
                    return TypedResults.Accepted("/api/sync/sources", run);
                }
            )
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("RequestSync")
            .WithSummary("Request a sync")
            .WithDescription(
                "Queues a sync of the given source and returns immediately with the created run."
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
