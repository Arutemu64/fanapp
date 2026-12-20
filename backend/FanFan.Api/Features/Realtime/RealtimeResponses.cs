using System.Text.Json.Nodes;
using Microsoft.OpenApi;
using static FanFan.Api.Common.OpenApiConfiguration;

namespace FanFan.Api.Features.Realtime;

internal static class RealtimeResponses
{
    internal static void StreamEvents(OpenApiResponses responses, OpenApiDocument? doc)
    {
        // The reference contract includes itemSchema even under OpenAPI 3.1.
        responses["200"] = new OpenApiResponse
        {
            Description = "SSE stream established.",
            Content = new Dictionary<string, IOpenApiMediaType>(StringComparer.Ordinal)
            {
                ["text/event-stream"] = new OpenApiMediaType()
                {
                    Extensions = new Dictionary<string, IOpenApiExtension>(StringComparer.Ordinal)
                    {
                        ["itemSchema"] = new JsonNodeExtension(
                            JsonNode.Parse(
                                """
                                {"type":"object","properties":{
                                    "data":{"type":"string"},
                                    "event":{"$ref":"#/components/schemas/SSEEventName"},
                                    "id":{"type":"string"},
                                    "retry":{"type":"integer","minimum":0,"format":"int32"}
                                }}
                                """
                            )!
                        ),
                    },
                },
            },
        };
    }
}
