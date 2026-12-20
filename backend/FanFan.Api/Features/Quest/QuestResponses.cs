using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using static FanFan.Api.Common.OpenApiConfiguration;

namespace FanFan.Api.Features.Quest;

internal static class QuestResponses
{
    internal static void GetQuest(OpenApiResponses responses, OpenApiDocument? doc)
    {
        responses.TryAdd(
            "403",
            ProblemRefResponse("The quest is disabled.", "ProblemDetails", doc)
        );
    }

    internal static void GetQuestPlayer(OpenApiResponses responses, OpenApiDocument? doc)
    {
        responses.TryAdd(
            "404",
            ProblemRefResponse("The user does not exist.", "ProblemDetails", doc)
        );
    }

    internal static void AwardQuestPoints(OpenApiResponses responses, OpenApiDocument? doc)
    {
        responses.TryAdd(
            "404",
            ProblemRefResponse("The user does not exist.", "ProblemDetails", doc)
        );
        responses.TryAdd(
            "409",
            ProblemRefResponse("The award ID is taken by a different award.", "ProblemDetails", doc)
        );
    }

    internal static void CancelQuestAward(OpenApiResponses responses, OpenApiDocument? doc)
    {
        responses.TryAdd(
            "404",
            ProblemRefResponse("The award does not exist.", "ProblemDetails", doc)
        );
        responses.TryAdd(
            "409",
            ProblemRefResponse(
                "The award is already cancelled or its window expired.",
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
        var clrType = context.JsonTypeInfo.Type;
        if (
            clrType == typeof(AwardQuestPointsRequest)
            && schema.Properties?["awardId"] is OpenApiSchema awardIdProp
        )
        {
            awardIdProp.Format = "uuid7";
        }
        return Task.CompletedTask;
    }
}
