using Microsoft.OpenApi;

namespace FanFan.Api.Common;

public static class OpenApiConfiguration
{
    internal const string SessionCookieSchemeName = "SessionCookie";

    internal static RouteHandlerBuilder WithContract(
        this RouteHandlerBuilder builder,
        Action<OpenApiResponses, OpenApiDocument?> configure
    ) =>
        builder.AddOpenApiOperationTransformer(
            (operation, context, _) =>
            {
                configure(operation.Responses ??= new OpenApiResponses(), context.Document);
                return Task.CompletedTask;
            }
        );

    internal static OpenApiHeader StringHeader(string description) =>
        new()
        {
            Description = description,
            Schema = new OpenApiSchema { Type = JsonSchemaType.String },
        };

    internal static OpenApiResponse RateLimitedProblemResponse(OpenApiDocument? document) =>
        new()
        {
            Description = "Rate limited — too many requests.",
            Headers = new Dictionary<string, IOpenApiHeader>(StringComparer.Ordinal)
            {
                ["Retry-After"] = new OpenApiHeader
                {
                    Description = "Seconds to wait before retrying.",
                    Schema = new OpenApiSchema { Type = JsonSchemaType.Integer, Format = "int32" },
                },
            },
            Content = new Dictionary<string, IOpenApiMediaType>(StringComparer.Ordinal)
            {
                [ProblemResponseWriter.MediaType] = new OpenApiMediaType
                {
                    Schema = new OpenApiSchemaReference("ProblemDetails", document),
                },
            },
        };

    internal static OpenApiResponse ProblemRefResponse(
        string description,
        string schemaId,
        OpenApiDocument? document
    ) =>
        new()
        {
            Description = description,
            Content = new Dictionary<string, IOpenApiMediaType>(StringComparer.Ordinal)
            {
                [ProblemResponseWriter.MediaType] = new OpenApiMediaType
                {
                    Schema = new OpenApiSchemaReference(schemaId, document),
                },
            },
        };
}
