using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using static FanFan.Api.Common.OpenApiConfiguration;

namespace FanFan.Api.Features.Notifications;

internal static class NotificationsResponses
{
    internal static void SendTestNotification(OpenApiResponses responses, OpenApiDocument? doc)
    {
        responses.TryAdd("429", RateLimitedProblemResponse(doc));
    }

    internal static void SendBroadcast(OpenApiResponses responses, OpenApiDocument? doc)
    {
        responses.TryAdd(
            "409",
            ProblemRefResponse(
                "The mailing ID belongs to a different broadcast.",
                "ProblemDetails",
                doc
            )
        );
    }

    internal static void CancelBroadcast(OpenApiResponses responses, OpenApiDocument? doc)
    {
        responses.TryAdd("404", ProblemRefResponse("Mailing not found.", "ProblemDetails", doc));
        responses.TryAdd(
            "409",
            ProblemRefResponse("Mailing cannot be cancelled.", "ProblemDetails", doc)
        );
    }

    internal static void CreatePushSubscription(OpenApiResponses responses, OpenApiDocument? doc)
    {
        responses.TryAdd(
            "409",
            ProblemRefResponse("Push subscription already exists.", "ProblemDetails", doc)
        );
    }

    internal static void DeletePushSubscription(OpenApiResponses responses, OpenApiDocument? doc)
    {
        responses.TryAdd(
            "404",
            ProblemRefResponse("No subscription has this endpoint.", "ProblemDetails", doc)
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
            clrType == typeof(SendBroadcastRequest)
            && schema.Properties?["mailingId"] is OpenApiSchema mailingIdProp
        )
        {
            mailingIdProp.Format = "uuid7";
        }
        return Task.CompletedTask;
    }
}
