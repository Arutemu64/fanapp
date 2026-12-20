using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using static FanFan.Api.Common.OpenApiConfiguration;

namespace FanFan.Api.Features.Feedback;

internal static class FeedbackResponses
{
    internal static void SubmitFeedback(OpenApiResponses responses, OpenApiDocument? doc)
    {
        responses.TryAdd(
            "409",
            ProblemRefResponse(
                "The feedback ID belongs to another submission.",
                "ProblemDetails",
                doc
            )
        );
    }

    internal static Task TransformSchemaAsync(
        OpenApiSchema schema,
        OpenApiSchemaTransformerContext context,
        CancellationToken cancellationToken
    )
    {
        if (
            context.JsonTypeInfo.Type == typeof(SubmitFeedbackRequest)
            && schema.Properties?["feedbackId"] is OpenApiSchema feedbackIdProp
        )
        {
            feedbackIdProp.Format = "uuid7";
        }

        return Task.CompletedTask;
    }
}
