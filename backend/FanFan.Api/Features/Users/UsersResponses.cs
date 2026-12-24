using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using static FanFan.Api.Common.OpenApiConfiguration;

namespace FanFan.Api.Features.Users;

internal static class UsersResponses
{
    internal static void UpdateCurrentUser(OpenApiResponses responses, OpenApiDocument? doc)
    {
        responses.TryAdd(
            "409",
            ProblemRefResponse("Username already taken.", "ProblemDetails", doc)
        );
    }

    internal static void UnlinkSocialAccount(OpenApiResponses responses, OpenApiDocument? doc)
    {
        responses.TryAdd("404", ProblemRefResponse("User not found.", "ProblemDetails", doc));
        responses.TryAdd(
            "409",
            ProblemRefResponse(
                "Cannot remove the user's last remaining sign-in method.",
                "ProblemDetails",
                doc
            )
        );
    }

    internal static void EnableVkNotifications(OpenApiResponses responses, OpenApiDocument? doc)
    {
        responses.TryAdd(
            "404",
            ProblemRefResponse("No social account is linked.", "ProblemDetails", doc)
        );
        responses.TryAdd(
            "409",
            ProblemRefResponse("Messenger delivery is not permitted yet.", "ProblemDetails", doc)
        );
        responses.TryAdd("429", ProblemRefResponse("Checked too recently.", "ProblemDetails", doc));
    }

    internal static void GetUser(OpenApiResponses responses, OpenApiDocument? doc)
    {
        responses.TryAdd("404", ProblemRefResponse("User not found.", "ProblemDetails", doc));
    }

    internal static void SetUserRole(OpenApiResponses responses, OpenApiDocument? doc)
    {
        responses.TryAdd(
            "400",
            ProblemRefResponse("Invalid access change.", "ProblemDetails", doc)
        );
        responses.TryAdd("404", ProblemRefResponse("User not found.", "ProblemDetails", doc));
    }

    internal static Task TransformSchemaAsync(
        OpenApiSchema schema,
        OpenApiSchemaTransformerContext context,
        CancellationToken cancellationToken
    )
    {
        var clrType = context.JsonTypeInfo.Type;
        if (
            (
                clrType == typeof(CurrentUserResponse)
                || clrType == typeof(UserListItemResponse)
                || clrType == typeof(UserDetailsResponse)
            ) && schema.Properties?["email"] is OpenApiSchema emailProp
        )
        {
            emailProp.Format = "email";
        }
        if (schema.Properties is not null && clrType == typeof(UpdateUserSettingsRequest))
        {
            if (schema.Properties.ContainsKey("receiveTelegramNotifications"))
            {
                schema.Properties["receiveTelegramNotifications"] = new FalseConstBooleanSchema();
            }

            if (schema.Properties.ContainsKey("receiveVkNotifications"))
            {
                schema.Properties["receiveVkNotifications"] = new FalseConstBooleanSchema();
            }
        }
        return Task.CompletedTask;
    }

    private sealed class FalseConstBooleanSchema : OpenApiSchema
    {
        public FalseConstBooleanSchema()
        {
            Type = JsonSchemaType.Boolean;
        }

        public override void SerializeAsV31(IOpenApiWriter writer)
        {
            writer.WriteStartObject();
            writer.WriteProperty("type", "boolean");
            writer.WriteProperty("const", value: false);
            writer.WriteEndObject();
        }
    }
}
