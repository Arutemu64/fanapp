using FanFan.Api.Common;
using Microsoft.OpenApi;
using static FanFan.Api.Common.OpenApiConfiguration;

namespace FanFan.Api.Features.Schedule;

internal static class FestEngineResponses
{
    internal static void ProcessEvent(OpenApiResponses responses, OpenApiDocument? doc)
    {
        responses.TryAdd(
            "400",
            ProblemRefResponse("The edit breaks a rule.", "ProblemDetails", doc)
        );
        responses.TryAdd(
            "403",
            ProblemRefResponse("The service user lacks schedule:manage.", "ProblemDetails", doc)
        );
        responses.TryAdd(
            "404",
            ProblemRefResponse(
                "Unknown endpoint, bad signature, or unknown number.",
                "ProblemDetails",
                doc
            )
        );
        responses["422"] = ProblemRefResponse("Malformed payload.", "ProblemDetails", doc);
        responses.TryAdd("429", RateLimitedProblemResponse(doc));
    }
}
