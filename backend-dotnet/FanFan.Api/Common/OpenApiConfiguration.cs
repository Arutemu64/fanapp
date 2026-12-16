using System.Reflection;
using System.Text.Json.Nodes;
using FanFan.Api.Features.Debug;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace FanFan.Api.Common;

public static class OpenApiConfiguration
{
    private const string SessionCookieSchemeName = "SessionCookie";
    private const string SessionCookieName = "session_id";

    private static readonly NullabilityInfoContext Nullability = new();

    public static IServiceCollection AddFanFanOpenApi(this IServiceCollection services)
    {
        services.AddOpenApi("v1", options =>
        {
            // Keep OpenAPI 3.1 to match shared/openapi/openapi.json and @hey-api/openapi-ts (.NET 11 defaults to 3.2).
            options.OpenApiVersion = OpenApiSpecVersion.OpenApi3_1;
            options.AddSchemaTransformer(TransformSchemasAsync);
            options.AddDocumentTransformer(TransformDocumentAsync);
            options.AddOperationTransformer(TransformOperationAsync);
        });

        return services;
    }

    private static Task TransformSchemasAsync(
        OpenApiSchema schema,
        OpenApiSchemaTransformerContext context,
        CancellationToken cancellationToken)
    {
        var clrType = context.JsonTypeInfo.Type;

        // The custom timestamp converter emits strings. Web defaults also allow reading
        // quoted integers, but responses always serialize them as numbers.
        if (clrType == typeof(DateTimeOffset))
        {
            schema.Type = JsonSchemaType.String;
            schema.Format = "date-time";
        }
        else if (clrType == typeof(int) || clrType == typeof(int?))
        {
            schema.Type = clrType == typeof(int?) ? JsonSchemaType.Integer | JsonSchemaType.Null : JsonSchemaType.Integer;
            schema.Pattern = null;
        }
        else if (clrType == typeof(HealthCheckOutput) && schema.Properties?["status"] is OpenApiSchema status)
        {
            status.Const = "healthy";
        }
        else if (typeof(IInputModel).IsAssignableFrom(clrType))
        {
            TransformInputModelSchema(schema, clrType);
        }

        return Task.CompletedTask;
    }

    private static void TransformInputModelSchema(OpenApiSchema schema, Type clrType)
    {
        schema.AdditionalPropertiesAllowed = false;
        schema.AdditionalProperties = null;

        if (schema.Properties is null)
        {
            return;
        }

        foreach (var prop in clrType.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!prop.PropertyType.IsGenericType ||
                prop.PropertyType.GetGenericTypeDefinition() != typeof(PatchField<>))
            {
                continue;
            }

            var snakeName = FanFanJson.ToSnakeCase(prop.Name);
            schema.Required?.Remove(snakeName);

            var innerType = prop.PropertyType.GetGenericArguments()[0];
            var underlying = Nullable.GetUnderlyingType(innerType) ?? innerType;
            var info = Nullability.Create(prop);
            var isNullable = Nullable.GetUnderlyingType(innerType) is not null ||
                             (info.GenericTypeArguments.Length == 1 &&
                              info.GenericTypeArguments[0].ReadState == NullabilityState.Nullable);

            schema.Properties[snakeName] = BuildPrimitiveOrDateTimeSchema(underlying, prop, isNullable);
        }
    }

    private static OpenApiSchema BuildPrimitiveOrDateTimeSchema(Type underlying, PropertyInfo prop, bool isNullable)
    {
        var baseType = underlying switch
        {
            _ when underlying == typeof(bool) => JsonSchemaType.Boolean,
            _ when underlying == typeof(int) || underlying == typeof(long) => JsonSchemaType.Integer,
            _ when underlying == typeof(double) || underlying == typeof(float) || underlying == typeof(decimal) => JsonSchemaType.Number,
            _ => JsonSchemaType.String,
        };

        var result = new OpenApiSchema
        {
            Type = isNullable ? baseType | JsonSchemaType.Null : baseType,
            Format = underlying == typeof(DateTimeOffset) || underlying == typeof(DateTime)
                ? "date-time"
                : underlying == typeof(int) ? "int32" : null,
        };

        var range = prop.GetCustomAttribute<System.ComponentModel.DataAnnotations.RangeAttribute>();
        if (range is not null)
        {
            result.Minimum = Convert.ToString(range.Minimum, System.Globalization.CultureInfo.InvariantCulture);
            result.Maximum = Convert.ToString(range.Maximum, System.Globalization.CultureInfo.InvariantCulture);
        }

        return result;
    }

    private static Task TransformDocumentAsync(
        OpenApiDocument document,
        OpenApiDocumentTransformerContext context,
        CancellationToken cancellationToken)
    {
        document.Info = new OpenApiInfo
        {
            Title = "FAN FAN API",
            Description =
                "Backend of the FAN FAN anime convention companion app: the programme, " +
                "voting, notifications, the quest and the staff tools. Errors are RFC 9457 " +
                "problem details; map them by `code`.",
            Version = typeof(OpenApiConfiguration).Assembly.GetName().Version?.ToString(3) ?? "2.1.0",
            Contact = new OpenApiContact
            {
                Name = "FAN FAN",
                Url = new Uri("https://github.com/Arutemu64/fanapp"),
            },
        };

        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        document.Components.SecuritySchemes[SessionCookieSchemeName] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.ApiKey,
            In = ParameterLocation.Cookie,
            Name = SessionCookieName,
        };

        document.Components.Schemas ??= new Dictionary<string, IOpenApiSchema>();
        document.Components.Schemas["ProblemDetails"] = BuildProblemDetailsSchema();
        document.Components.Schemas["ValidationErrorDetail"] = BuildValidationErrorDetailSchema();
        document.Components.Schemas["ValidationProblem"] = BuildValidationProblemSchema();

        return Task.CompletedTask;
    }

    private static Task TransformOperationAsync(
        OpenApiOperation operation,
        OpenApiOperationTransformerContext context,
        CancellationToken cancellationToken)
    {
        operation.Responses ??= new OpenApiResponses();

        var metadata = context.Description.ActionDescriptor.EndpointMetadata;
        var allowAnonymous = metadata.OfType<IAllowAnonymous>().Any();
        var authorize = !allowAnonymous && metadata.OfType<IAuthorizeData>().Any();

        if (authorize)
        {
            operation.Security ??= new List<OpenApiSecurityRequirement>();
            operation.Security.Add(new OpenApiSecurityRequirement
            {
                [new OpenApiSecuritySchemeReference(SessionCookieSchemeName, context.Document)] = [],
            });

            operation.Responses.TryAdd("401", ProblemRefResponse("Not authenticated.", "ProblemDetails", context.Document));
            operation.Responses.TryAdd("403", ProblemRefResponse("Access denied.", "ProblemDetails", context.Document));
        }

        if (context.Description.RelativePath?.Trim('/') == "settings")
        {
            operation.Responses.TryAdd("404", ProblemRefResponse("Settings unavailable.", "ProblemDetails", context.Document));
        }

        var takesInput = (operation.Parameters is { Count: > 0 }) || operation.RequestBody is not null;
        if (takesInput)
        {
            operation.Responses["422"] = ProblemRefResponse("Request validation error.", "ValidationProblem", context.Document);
        }

        operation.Responses.TryAdd("default", ProblemRefResponse("Unexpected error.", "ProblemDetails", context.Document));

        return Task.CompletedTask;
    }

    private static OpenApiResponse ProblemRefResponse(string description, string schemaId, OpenApiDocument? document) =>
        new()
        {
            Description = description,
            Content = new Dictionary<string, IOpenApiMediaType>
            {
                [ProblemResponseWriter.MediaType] = new OpenApiMediaType()
                {
                    Schema = new OpenApiSchemaReference(schemaId, document),
                },
            },
        };

    private static OpenApiSchema BuildProblemDetailsSchema() =>
        new()
        {
            Title = "ProblemDetails",
            Type = JsonSchemaType.Object,
            AdditionalPropertiesAllowed = true,
            Required = new HashSet<string> { "type", "title", "status", "code" },
            Properties = new Dictionary<string, IOpenApiSchema>
            {
                ["type"] = new OpenApiSchema { Type = JsonSchemaType.String },
                ["title"] = new OpenApiSchema { Type = JsonSchemaType.String },
                ["status"] = new OpenApiSchema { Type = JsonSchemaType.Integer, Format = "int32" },
                ["code"] = new OpenApiSchema
                {
                    Type = JsonSchemaType.String,
                    Enum = ErrorCodes.ClientFacing
                        .Select(code => (JsonNode)JsonValue.Create(code)!)
                        .ToList(),
                },
                ["request_id"] = new OpenApiSchema
                {
                    Type = JsonSchemaType.String | JsonSchemaType.Null,
                    Description = "Log reference for an unexpected server error.",
                },
            },
        };

    private static OpenApiSchema BuildValidationErrorDetailSchema() =>
        new()
        {
            Title = "ValidationErrorDetail",
            Type = JsonSchemaType.Object,
            Required = new HashSet<string> { "loc", "type" },
            Properties = new Dictionary<string, IOpenApiSchema>
            {
                ["loc"] = new OpenApiSchema
                {
                    Type = JsonSchemaType.Array,
                    Items = new OpenApiSchema { Type = JsonSchemaType.String | JsonSchemaType.Integer },
                },
                ["type"] = new OpenApiSchema { Type = JsonSchemaType.String },
                ["ctx"] = new OpenApiSchema
                {
                    Type = JsonSchemaType.Object,
                    AdditionalPropertiesAllowed = true,
                },
            },
        };

    private static OpenApiSchema BuildValidationProblemSchema() =>
        new()
        {
            Title = "ValidationProblem",
            Type = JsonSchemaType.Object,
            AdditionalPropertiesAllowed = true,
            Required = new HashSet<string> { "type", "title", "status", "code", "errors" },
            Properties = new Dictionary<string, IOpenApiSchema>
            {
                ["type"] = new OpenApiSchema { Type = JsonSchemaType.String },
                ["title"] = new OpenApiSchema { Type = JsonSchemaType.String },
                ["status"] = new OpenApiSchema { Type = JsonSchemaType.Integer, Format = "int32" },
                ["code"] = new OpenApiSchema
                {
                    Type = JsonSchemaType.String,
                    Const = "VALIDATION_ERROR",
                },
                ["errors"] = new OpenApiSchema
                {
                    Type = JsonSchemaType.Array,
                    Items = new OpenApiSchemaReference("ValidationErrorDetail", null),
                },
            },
        };
}
