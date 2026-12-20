using Microsoft.OpenApi;
using static FanFan.Api.Common.OpenApiConfiguration;

namespace FanFan.Api.Features.Sync;

internal static class SyncResponses
{
    internal static void RequestSync(OpenApiResponses responses, OpenApiDocument? doc)
    {
        responses.TryAdd(
            "409",
            ProblemRefResponse("A sync for this source is already running.", "ProblemDetails", doc)
        );
        if (
            responses.TryGetValue("202", out var acceptedRaw)
            && acceptedRaw is OpenApiResponse accepted
        )
        {
            accepted.Headers = new Dictionary<string, IOpenApiHeader>(StringComparer.Ordinal)
            {
                ["Location"] = StringHeader("The status resource to re-read for progress."),
            };
        }
    }
}
