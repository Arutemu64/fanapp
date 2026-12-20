using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using static FanFan.Api.Common.OpenApiConfiguration;

namespace FanFan.Api.Features.Tickets;

internal static class TicketsResponses
{
    internal static void LinkTicket(OpenApiResponses responses, OpenApiDocument? doc)
    {
        responses.TryAdd("404", ProblemRefResponse("Ticket not found.", "ProblemDetails", doc));
        responses.TryAdd(
            "409",
            ProblemRefResponse("Ticket cannot be linked.", "ProblemDetails", doc)
        );
    }

    internal static void CreateTicketBatch(OpenApiResponses responses, OpenApiDocument? doc)
    {
        responses.TryAdd(
            "409",
            ProblemRefResponse("The batch ID belongs to a different batch.", "ProblemDetails", doc)
        );
    }

    internal static void ProcessTcloudOrder(OpenApiResponses responses, OpenApiDocument? doc)
    {
        responses.TryAdd(
            "400",
            ProblemRefResponse("Invalid webhook payload.", "ProblemDetails", doc)
        );
        responses.TryAdd("404", new OpenApiResponse { Description = "Unknown endpoint." });
    }

    internal static Task TransformSchemaAsync(
        OpenApiSchema schema,
        OpenApiSchemaTransformerContext context,
        CancellationToken cancellationToken
    )
    {
        var clrType = context.JsonTypeInfo.Type;
        if (
            clrType == typeof(GenerateTicketsRequest)
            && schema.Properties?["batchId"] is OpenApiSchema batchIdProp
        )
        {
            batchIdProp.Format = "uuid7";
        }
        return Task.CompletedTask;
    }
}
