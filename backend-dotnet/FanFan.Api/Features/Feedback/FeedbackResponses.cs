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
            context.JsonTypeInfo.Type == typeof(SubmitFeedbackInput)
            && schema.Properties is not null
        )
        {
            if (
                schema.Properties.TryGetValue("feedback_id", out var rawId)
                && rawId is OpenApiSchema feedbackIdProp
            )
            {
                feedbackIdProp.Format = "uuid7";
            }

            if (
                schema.Properties.TryGetValue("text", out var rawText)
                && rawText is OpenApiSchema textProp
            )
            {
                textProp.MinLength = SubmitFeedbackInput.TextMinLength;
                textProp.MaxLength = SubmitFeedbackInput.TextMaxLength;
            }
        }

        return Task.CompletedTask;
    }
}
