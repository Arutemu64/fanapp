using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Reflection;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace FanFan.Api.Common;

public static class OpenApiConfiguration
{
    private const string SessionCookieSchemeName = "SessionCookie";
    private const string SessionCookieName = "session_id";

    private static readonly NullabilityInfoContext Nullability = new();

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

    internal static Task TransformSchemasAsync(
        OpenApiSchema schema,
        OpenApiSchemaTransformerContext context,
        CancellationToken cancellationToken
    )
    {
        var clrType = context.JsonTypeInfo.Type;

        if (clrType.IsEnum && schema.Enum is { Count: > 0 })
        {
            schema.Type = JsonSchemaType.String;
        }
        else if (clrType == typeof(DateTimeOffset) || clrType == typeof(DateTimeOffset?))
        {
            schema.Type =
                clrType == typeof(DateTimeOffset?)
                    ? JsonSchemaType.String | JsonSchemaType.Null
                    : JsonSchemaType.String;
            schema.Format = "date-time";
        }
        else if (clrType == typeof(int) || clrType == typeof(int?))
        {
            schema.Type =
                clrType == typeof(int?)
                    ? JsonSchemaType.Integer | JsonSchemaType.Null
                    : JsonSchemaType.Integer;
            schema.Pattern = null;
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
            var snakeName = FanFanJson.ToSnakeCase(prop.Name);

            if (
                prop.PropertyType.IsGenericType
                && prop.PropertyType.GetGenericTypeDefinition() == typeof(PatchField<>)
            )
            {
                schema.Required?.Remove(snakeName);

                var innerType = prop.PropertyType.GetGenericArguments()[0];
                var underlying = Nullable.GetUnderlyingType(innerType) ?? innerType;
                var info = Nullability.Create(prop);
                var isNullable =
                    Nullable.GetUnderlyingType(innerType) is not null
                    || (
                        info.GenericTypeArguments.Length == 1
                        && info.GenericTypeArguments[0].ReadState == NullabilityState.Nullable
                    );

                schema.Properties[snakeName] = BuildPropertySchema(underlying, prop, isNullable);
                continue;
            }

            if (
                schema.Properties.TryGetValue(snakeName, out var propSchema)
                && propSchema is OpenApiSchema mutableProp
            )
            {
                ApplyValidationMetadata(mutableProp, prop);
            }
        }
    }

    private static OpenApiSchema BuildPropertySchema(
        Type underlying,
        PropertyInfo prop,
        bool isNullable
    )
    {
        var baseType = underlying switch
        {
            _ when underlying == typeof(bool) => JsonSchemaType.Boolean,
            _ when underlying == typeof(int) || underlying == typeof(long) =>
                JsonSchemaType.Integer,
            _ when underlying == typeof(double)
                    || underlying == typeof(float)
                    || underlying == typeof(decimal) => JsonSchemaType.Number,
            _ => JsonSchemaType.String,
        };

        var result = new OpenApiSchema
        {
            Type = isNullable ? baseType | JsonSchemaType.Null : baseType,
            Format =
                underlying == typeof(DateTimeOffset) || underlying == typeof(DateTime) ? "date-time"
                : underlying == typeof(int) ? "int32"
                : null,
        };

        if (underlying == typeof(Guid))
        {
            result.Format = "uuid";
        }

        ApplyValidationMetadata(result, prop);
        return result;
    }

    private static void ApplyValidationMetadata(OpenApiSchema target, PropertyInfo prop)
    {
        if (
            prop.GetCustomAttribute<StrictEmailAddressAttribute>() is not null
            || prop.GetCustomAttribute<EmailAddressAttribute>() is not null
        )
        {
            target.Format = "email";
        }

        if (prop.GetCustomAttribute<RangeAttribute>() is { } range)
        {
            target.Minimum = Convert.ToString(range.Minimum, CultureInfo.InvariantCulture);
            target.Maximum = Convert.ToString(range.Maximum, CultureInfo.InvariantCulture);
        }

        if (prop.GetCustomAttribute<MinLengthAttribute>() is { } minLen)
        {
            if (target.Type is { } schemaType && schemaType.HasFlag(JsonSchemaType.Array))
            {
                target.MinItems = minLen.Length;
            }
            else
            {
                target.MinLength = minLen.Length;
            }
        }

        if (prop.GetCustomAttribute<MaxLengthAttribute>() is { } maxLen)
        {
            if (target.Type is { } schemaType && schemaType.HasFlag(JsonSchemaType.Array))
            {
                target.MaxItems = maxLen.Length;
            }
            else
            {
                target.MaxLength = maxLen.Length;
            }
        }

        if (prop.GetCustomAttribute<StringLengthAttribute>() is { } strLen)
        {
            if (strLen.MinimumLength > 0)
            {
                target.MinLength = strLen.MinimumLength;
            }

            target.MaxLength = strLen.MaximumLength;
        }

        if (prop.GetCustomAttribute<RuneLengthAttribute>() is { } runeLen)
        {
            if (runeLen.MinimumLength > 0)
            {
                target.MinLength = runeLen.MinimumLength;
            }

            target.MaxLength = runeLen.MaximumLength;
        }

        if (prop.GetCustomAttribute<RegularExpressionAttribute>() is { } regex)
        {
            target.Pattern = regex.Pattern;
        }
    }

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
                + "problem details; map them by `code`.",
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
        document.Components.Schemas["ValidationErrorDetail"] = BuildValidationErrorDetailSchema();
        document.Components.Schemas["ValidationProblem"] = BuildValidationProblemSchema();

        return Task.CompletedTask;
    }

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

        if (operation.Parameters is not null)
        {
            for (var i = 0; i < operation.Parameters.Count; i++)
            {
                if (
                    operation.Parameters[i] is OpenApiParameter
                    {
                        Name: "provider",
                        In: ParameterLocation.Path
                    } providerParam
                )
                {
                    providerParam.Schema = new OpenApiSchemaReference(
                        "SocialProvider",
                        context.Document
                    );
                }
                else if (
                    operation.Parameters[i] is OpenApiParameter
                    {
                        Name: "permission",
                        In: ParameterLocation.Path
                    } permissionParam
                )
                {
                    permissionParam.Schema = new OpenApiSchemaReference(
                        "Permission",
                        context.Document
                    );
                }
                else if (
                    operation.Parameters[i] is OpenApiParameter
                    {
                        Name: "source",
                        In: ParameterLocation.Path
                    } sourceParam
                )
                {
                    sourceParam.Schema = new OpenApiSchemaReference("SyncSource", context.Document);
                }
                else if (
                    operation.Parameters[i] is OpenApiParameter
                    {
                        Name: "role",
                        In: ParameterLocation.Query
                    } roleParam
                )
                {
                    roleParam.Schema = new OpenApiSchema
                    {
                        AnyOf =
                        [
                            new OpenApiSchemaReference("UserRole", context.Document),
                            new OpenApiSchema { Type = JsonSchemaType.Null },
                        ],
                    };
                }
                else if (
                    operation.Parameters[i] is OpenApiParameter
                    {
                        Name: "has_ticket",
                        In: ParameterLocation.Query
                    } hasTicketParam
                )
                {
                    hasTicketParam.Schema = new OpenApiSchema
                    {
                        Type = JsonSchemaType.Boolean | JsonSchemaType.Null,
                    };
                }
                else if (
                    operation.Parameters[i] is OpenApiParameter
                    {
                        In: ParameterLocation.Query or ParameterLocation.Header,
                        Required: false,
                        Schema: OpenApiSchema { Type: JsonSchemaType.String } querySchema
                    }
                )
                {
                    querySchema.Type = JsonSchemaType.String | JsonSchemaType.Null;
                }
            }
        }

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

            operation.Responses.TryAdd(
                "401",
                ProblemRefResponse("Not authenticated.", "ProblemDetails", context.Document)
            );
            operation.Responses.TryAdd(
                "403",
                ProblemRefResponse("Access denied.", "ProblemDetails", context.Document)
            );
        }

        var takesInput =
            (operation.Parameters is { Count: > 0 }) || operation.RequestBody is not null;
        if (takesInput)
        {
            operation.Responses.TryAdd(
                "422",
                ProblemRefResponse(
                    "Request validation error.",
                    "ValidationProblem",
                    context.Document
                )
            );
        }

        operation.Responses.TryAdd(
            "default",
            ProblemRefResponse("Unexpected error.", "ProblemDetails", context.Document)
        );

        return Task.CompletedTask;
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
            Required = new HashSet<string>(StringComparer.Ordinal) { "loc", "type" },
            Properties = new Dictionary<string, IOpenApiSchema>(StringComparer.Ordinal)
            {
                ["loc"] = new OpenApiSchema
                {
                    Type = JsonSchemaType.Array,
                    Items = new OpenApiSchema
                    {
                        Type = JsonSchemaType.String | JsonSchemaType.Integer,
                    },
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
            Required = new HashSet<string>(StringComparer.Ordinal)
            {
                "type",
                "title",
                "status",
                "code",
                "errors",
            },
            Properties = new Dictionary<string, IOpenApiSchema>(StringComparer.Ordinal)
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
