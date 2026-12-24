using System.Text.Json.Nodes;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using static FanFan.Api.Common.OpenApiConfiguration;

namespace FanFan.Api.Common;

internal static class OpenApiDocumentTransformer
{
    private const string SessionCookieName = "session_id";

    internal static Task TransformDocumentAsync(
        OpenApiDocument document,
        OpenApiDocumentTransformerContext context,
        CancellationToken cancellationToken
    )
    {
        document.Info = new OpenApiInfo
        {
            Title = "FAN FAN API",
            Description =
                "Backend of the FAN FAN anime convention companion app: the programme, "
                + "voting, notifications, the quest and the staff tools. Errors are RFC 9457 "
                + "problem details; map them by `code`. Browser writes require the X-FanFan-Client: web header.",
            Version = typeof(OpenApiConfiguration).Assembly.GetName().Version?.ToString(3)
                ?? "2.1.0",
            Contact = new OpenApiContact
            {
                Name = "FAN FAN",
                Url = new Uri("https://github.com/Arutemu64/fanapp"),
            },
        };

        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>(
            StringComparer.Ordinal
        );
        document.Components.SecuritySchemes[SessionCookieSchemeName] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.ApiKey,
            In = ParameterLocation.Cookie,
            Name = SessionCookieName,
        };

        document.Components.Schemas ??= new Dictionary<string, IOpenApiSchema>(
            StringComparer.Ordinal
        );
        document.Components.Schemas.Remove("JsonObject");
        document.Components.Schemas["SSEEventName"] = new OpenApiSchema
        {
            Type = JsonSchemaType.String,
            Enum =
            [
                "connection_established",
                "ping",
                "schedule_updated",
                "notification_created",
                "sync_run_updated",
                "config_updated",
            ],
        };
        document.Components.Schemas.Remove("JsonNode");
        document.Components.Schemas["ProblemDetails"] = BuildProblemDetailsSchema();

        return Task.CompletedTask;
    }

    private static OpenApiSchema BuildProblemDetailsSchema() =>
        new()
        {
            Title = "ProblemDetails",
            Type = JsonSchemaType.Object,
            AdditionalPropertiesAllowed = true,
            Required = new HashSet<string>(StringComparer.Ordinal)
            {
                "type",
                "title",
                "status",
                "code",
            },
            Properties = new Dictionary<string, IOpenApiSchema>(StringComparer.Ordinal)
            {
                ["type"] = new OpenApiSchema { Type = JsonSchemaType.String },
                ["title"] = new OpenApiSchema { Type = JsonSchemaType.String },
                ["status"] = new OpenApiSchema { Type = JsonSchemaType.Integer, Format = "int32" },
                ["code"] = new OpenApiSchema
                {
                    Type = JsonSchemaType.String,
                    Enum = ErrorCodes
                        .ClientFacing.Select(code => (JsonNode)JsonValue.Create(code)!)
                        .ToList(),
                },
                ["errors"] = new OpenApiSchema
                {
                    Type = JsonSchemaType.Object,
                    AdditionalProperties = new OpenApiSchema
                    {
                        Type = JsonSchemaType.Array,
                        Items = new OpenApiSchema { Type = JsonSchemaType.String },
                    },
                },
                ["limits"] = new OpenApiSchema
                {
                    Type = JsonSchemaType.Object,
                    AdditionalPropertiesAllowed = true,
                },
                ["requestId"] = new OpenApiSchema
                {
                    Type = JsonSchemaType.String | JsonSchemaType.Null,
                    Description = "Log reference for an unexpected server error.",
                },
            },
        };
}
