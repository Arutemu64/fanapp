using FanFan.Api.Common;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using static FanFan.Api.Common.OpenApiConfiguration;

namespace FanFan.Api.Features.Schedule;

internal static class ScheduleResponses
{
    internal static void GetSchedule(OpenApiResponses responses, OpenApiDocument? doc)
    {
        foreach (var status in new[] { "200", "304" })
        {
            if (responses[status] is OpenApiResponse response)
            {
                response.Headers = new Dictionary<string, IOpenApiHeader>(StringComparer.Ordinal)
                {
                    ["ETag"] = StringHeader("Schedule version for If-None-Match."),
                    ["Cache-Control"] = StringHeader("Revalidate the schedule before reuse."),
                };
            }
        }
    }

    internal static void SetCurrentEvent(OpenApiResponses responses, OpenApiDocument? doc)
    {
        responses.TryAdd(
            "400",
            ProblemRefResponse("Invalid stage operation.", "ProblemDetails", doc)
        );
        responses.TryAdd("404", ProblemRefResponse("Event not found.", "ProblemDetails", doc));
        responses.TryAdd("429", RateLimitedProblemResponse(doc));
    }

    internal static void ClearCurrentEvent(OpenApiResponses responses, OpenApiDocument? doc)
    {
        responses.TryAdd("429", RateLimitedProblemResponse(doc));
    }

    internal static void UndoScheduleChange(OpenApiResponses responses, OpenApiDocument? doc)
    {
        responses.TryAdd("404", ProblemRefResponse("Record not found.", "ProblemDetails", doc));
    }

    internal static void CreateSubscription(OpenApiResponses responses, OpenApiDocument? doc)
    {
        responses.TryAdd("404", ProblemRefResponse("Event not found.", "ProblemDetails", doc));
        responses.TryAdd("409", ProblemRefResponse("Already subscribed.", "ProblemDetails", doc));
        if (responses["201"] is OpenApiResponse created)
        {
            created.Headers = new Dictionary<string, IOpenApiHeader>(StringComparer.Ordinal)
            {
                ["Location"] = StringHeader("Created subscription."),
            };
        }
    }

    internal static Task TransformSchemaAsync(
        OpenApiSchema schema,
        OpenApiSchemaTransformerContext context,
        CancellationToken cancellationToken
    )
    {
        var clrType = context.JsonTypeInfo.Type;
        if (
            clrType == typeof(InvalidScheduleFileProblem)
            && schema.Properties?["code"] is OpenApiSchema code
        )
        {
            code.Const = ErrorCodes.InvalidScheduleFile;
            schema.AdditionalPropertiesAllowed = true;
        }
        if (schema.Properties is not null && clrType == typeof(ImportScheduleRequest))
        {
            schema.Properties["file"] = new OpenApiSchema
            {
                Type = JsonSchemaType.String,
                Format = "binary",
            };
        }

        return Task.CompletedTask;
    }
}
