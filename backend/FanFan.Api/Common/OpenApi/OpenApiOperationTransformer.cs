using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using static FanFan.Api.Common.OpenApiConfiguration;

namespace FanFan.Api.Common;

internal static class OpenApiOperationTransformer
{
    internal static Task TransformOperationAsync(
        OpenApiOperation operation,
        OpenApiOperationTransformerContext context,
        CancellationToken cancellationToken
    )
    {
        operation.Responses ??= new OpenApiResponses();

        StripEmptyStatusBodyContent(operation.Responses, "204");
        StripEmptyStatusBodyContent(operation.Responses, "302");
        StripEmptyStatusBodyContent(operation.Responses, "303");

        NormalizeParameters(operation, context);
        AddWriteProtection(operation.Responses, context);
        ApplyAuthorization(operation, operation.Responses, context);
        AddStandardResponses(operation, operation.Responses, context);
        return Task.CompletedTask;
    }

    private static void NormalizeParameters(
        OpenApiOperation operation,
        OpenApiOperationTransformerContext context
    )
    {
        if (operation.Parameters is null)
        {
            return;
        }

        foreach (var parameter in operation.Parameters.OfType<OpenApiParameter>())
        {
            switch (parameter.In, parameter.Name)
            {
                case (ParameterLocation.Path, "provider"):
                    parameter.Schema = new OpenApiSchemaReference(
                        "SocialProvider",
                        context.Document
                    );
                    break;
                case (ParameterLocation.Path, "permission"):
                    parameter.Schema = new OpenApiSchemaReference("Permission", context.Document);
                    break;
                case (ParameterLocation.Path, "source"):
                    parameter.Schema = new OpenApiSchemaReference("SyncSource", context.Document);
                    break;
                case (ParameterLocation.Query, "role"):
                    parameter.Schema = new OpenApiSchema
                    {
                        AnyOf =
                        [
                            new OpenApiSchemaReference("UserRole", context.Document),
                            new OpenApiSchema { Type = JsonSchemaType.Null },
                        ],
                    };
                    break;
                case (ParameterLocation.Query, "hasTicket"):
                    parameter.Schema = new OpenApiSchema
                    {
                        Type = JsonSchemaType.Boolean | JsonSchemaType.Null,
                    };
                    break;
                case (ParameterLocation.Query or ParameterLocation.Header, _)
                    when !parameter.Required
                        && parameter.Schema is OpenApiSchema { Type: JsonSchemaType.String } schema:
                    schema.Type = JsonSchemaType.String | JsonSchemaType.Null;
                    break;
            }
        }
    }

    private static void AddWriteProtection(
        OpenApiResponses responses,
        OpenApiOperationTransformerContext context
    )
    {
        if (
            context.Description.HttpMethod is "POST" or "PUT" or "PATCH" or "DELETE"
            && context.Description.RelativePath?.StartsWith(
                "webhooks/",
                StringComparison.OrdinalIgnoreCase
            ) != true
        )
        {
            responses.TryAdd(
                "403",
                ProblemRefResponse(
                    "Access denied, missing client header or untrusted origin.",
                    "ProblemDetails",
                    context.Document
                )
            );
        }
    }

    private static void ApplyAuthorization(
        OpenApiOperation operation,
        OpenApiResponses responses,
        OpenApiOperationTransformerContext context
    )
    {
        var metadata = context.Description.ActionDescriptor.EndpointMetadata;
        var allowAnonymous = metadata.OfType<IAllowAnonymous>().Any();
        var authorize = !allowAnonymous && metadata.OfType<IAuthorizeData>().Any();

        if (authorize)
        {
            operation.Security ??= new List<OpenApiSecurityRequirement>();
            operation.Security.Add(
                new OpenApiSecurityRequirement
                {
                    [
                        new OpenApiSecuritySchemeReference(
                            SessionCookieSchemeName,
                            context.Document
                        )
                    ] = [],
                }
            );

            responses.TryAdd(
                "401",
                ProblemRefResponse("Not authenticated.", "ProblemDetails", context.Document)
            );
            responses.TryAdd(
                "403",
                ProblemRefResponse("Access denied.", "ProblemDetails", context.Document)
            );
        }
    }

    private static void AddStandardResponses(
        OpenApiOperation operation,
        OpenApiResponses responses,
        OpenApiOperationTransformerContext context
    )
    {
        if (operation.Parameters is { Count: > 0 } || operation.RequestBody is not null)
        {
            responses.TryAdd(
                "400",
                ProblemRefResponse("Invalid request.", "ProblemDetails", context.Document)
            );
        }

        responses.TryAdd(
            "default",
            ProblemRefResponse("Unexpected error.", "ProblemDetails", context.Document)
        );
    }

    private static void StripEmptyStatusBodyContent(OpenApiResponses responses, string statusCode)
    {
        if (
            responses.TryGetValue(statusCode, out var response)
            && response is OpenApiResponse mutable
        )
        {
            mutable.Content = null;
        }
    }
}
