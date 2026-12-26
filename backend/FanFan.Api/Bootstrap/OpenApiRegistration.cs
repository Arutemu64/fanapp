using System.Globalization;
using System.Reflection;
using System.Text.Json.Nodes;
using FanFan.Api.Common;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace FanFan.Api.Bootstrap;

internal static class OpenApiRegistration
{
    private const string SessionCookieSchemeName = "SessionCookie";
    private const string SessionCookieName = "session_id";

    internal static async Task ExportOpenApiAsync(this WebApplication app, string output)
    {
        // Register mapped endpoints for API Explorer without starting hosted jobs or Kestrel.
        app.UseRouting();
        app.UseEndpoints(_ => { });
        await using var scope = app.Services.CreateAsyncScope();
        var provider = scope.ServiceProvider.GetRequiredKeyedService<IOpenApiDocumentProvider>(
            "v1"
        );
        var document = await provider.GetOpenApiDocumentAsync();
        if (document.Paths is not { Count: > 0 })
        {
            throw new InvalidOperationException("Cannot export an empty API document.");
        }

        document.Servers = null;
        var json = await document.SerializeAsJsonAsync(OpenApiSpecVersion.OpenApi3_2);
        await File.WriteAllTextAsync(output, json + Environment.NewLine);
    }

    public static IServiceCollection AddFanFanOpenApi(this IServiceCollection services)
    {
        services.AddOpenApi(options =>
        {
            options.CreateSchemaReferenceId = typeInfo =>
                typeInfo.Type == typeof(PermissionGrant)
                    ? "Permission"
                    : OpenApiOptions.CreateDefaultSchemaReferenceId(typeInfo);
            options.AddSchemaTransformer(TransformSchemaAsync);
            options.AddOperationTransformer(TransformOperationAsync);
            options.AddDocumentTransformer(TransformDocumentAsync);
        });

        return services;
    }

    private static async Task TransformSchemaAsync(
        OpenApiSchema schema,
        OpenApiSchemaTransformerContext context,
        CancellationToken cancellationToken
    )
    {
        var clrType = context.JsonTypeInfo.Type;

        if (clrType.IsEnum && schema.Enum is { Count: > 0 })
        {
            schema.Type = JsonSchemaType.String;
            return;
        }

        if (clrType == typeof(DateTimeOffset) || clrType == typeof(DateTimeOffset?))
        {
            schema.Type =
                clrType == typeof(DateTimeOffset?)
                    ? JsonSchemaType.String | JsonSchemaType.Null
                    : JsonSchemaType.String;
            schema.Format = "date-time";
            return;
        }

        if (schema.Properties is null)
        {
            return;
        }

        foreach (var prop in clrType.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            var jsonName = FanFanJson.PropertyName(prop.Name);
            if (
                prop.PropertyType.IsGenericType
                && prop.PropertyType.GetGenericTypeDefinition() == typeof(PatchField<>)
            )
            {
                schema.Required?.Remove(jsonName);
                var innerType = prop.PropertyType.GetGenericArguments()[0];
                var field = await context.GetOrCreateSchemaAsync(
                    innerType,
                    cancellationToken: cancellationToken
                );
                if (Nullable.GetUnderlyingType(innerType) is not null)
                {
                    field.Type |= JsonSchemaType.Null;
                }

                ApplyPatchConstraints(prop, field);
                schema.Properties[jsonName] = field;
                continue;
            }

            if (
                schema.Properties.TryGetValue(jsonName, out var propSchema)
                && propSchema is OpenApiSchema mutableProp
            )
            {
                if (prop.IsDefined(typeof(UuidV7Attribute)))
                {
                    mutableProp.Description = "Must be a UUIDv7.";
                }

                if (prop.GetCustomAttribute<StrictEmailAddressAttribute>() is not null)
                {
                    mutableProp.Format = "email";
                }

                if (prop.GetCustomAttribute<RuneLengthAttribute>() is { } runeLen)
                {
                    if (runeLen.MinimumLength > 0)
                    {
                        mutableProp.MinLength = runeLen.MinimumLength;
                    }

                    mutableProp.MaxLength = runeLen.MaximumLength;
                }
            }
        }
    }

    private static void ApplyPatchConstraints(PropertyInfo prop, OpenApiSchema schema)
    {
        if (prop.GetCustomAttribute<PatchRangeAttribute>() is { } range)
        {
            schema.Minimum = Convert.ToString(range.Minimum, CultureInfo.InvariantCulture);
            schema.Maximum = Convert.ToString(range.Maximum, CultureInfo.InvariantCulture);
        }

        if (prop.GetCustomAttribute<PatchPatternAttribute>() is { } pattern)
        {
            schema.Pattern = pattern.Pattern;
            schema.MinLength = pattern.MinLength;
            schema.MaxLength = pattern.MaxLength;
        }

        if (prop.IsDefined(typeof(DisableOnlyAttribute)))
        {
            schema.Enum = [JsonValue.Create(false)!];
        }
    }

    private static Task TransformOperationAsync(
        OpenApiOperation operation,
        OpenApiOperationTransformerContext context,
        CancellationToken cancellationToken
    )
    {
        operation.Responses ??= new OpenApiResponses();

        if (operation.Parameters is not null)
        {
            foreach (var parameter in operation.Parameters.OfType<OpenApiParameter>())
            {
                parameter.Schema = (parameter.In, parameter.Name) switch
                {
                    (ParameterLocation.Path, "provider") => new OpenApiSchemaReference(
                        "SocialProvider",
                        context.Document
                    ),
                    (ParameterLocation.Path, "permission") => new OpenApiSchemaReference(
                        "Permission",
                        context.Document
                    ),
                    (ParameterLocation.Path, "source") => new OpenApiSchemaReference(
                        "SyncSource",
                        context.Document
                    ),
                    (ParameterLocation.Query, "role") => new OpenApiSchemaReference(
                        "UserRole",
                        context.Document
                    ),
                    _ => parameter.Schema,
                };
            }
        }

        if (
            context.Description.HttpMethod is "POST" or "PUT" or "PATCH" or "DELETE"
            && context.Description.RelativePath?.StartsWith(
                "webhooks/",
                StringComparison.OrdinalIgnoreCase
            ) != true
        )
        {
            operation.Responses.TryAdd(
                "403",
                ProblemResponse(
                    "Access denied, missing client header or untrusted origin.",
                    context.Document
                )
            );
        }

        var metadata = context.Description.ActionDescriptor.EndpointMetadata;
        var allowAnonymous = metadata.OfType<IAllowAnonymous>().Any();
        if (!allowAnonymous && metadata.OfType<IAuthorizeData>().Any())
        {
            operation.Security ??= [];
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
                ProblemResponse("Not authenticated.", context.Document)
            );
            operation.Responses.TryAdd("403", ProblemResponse("Access denied.", context.Document));
        }

        if (operation.Parameters is { Count: > 0 } || operation.RequestBody is not null)
        {
            operation.Responses.TryAdd(
                "400",
                ProblemResponse("Invalid request.", context.Document)
            );
        }

        operation.Responses.TryAdd(
            "default",
            ProblemResponse("Unexpected error.", context.Document)
        );
        return Task.CompletedTask;
    }

    private static OpenApiResponse ProblemResponse(string description, OpenApiDocument? document) =>
        new()
        {
            Description = description,
            Content = new Dictionary<string, IOpenApiMediaType>(StringComparer.Ordinal)
            {
                [ProblemResponseWriter.MediaType] = new OpenApiMediaType
                {
                    Schema = new OpenApiSchemaReference("ProblemDetails", document),
                },
            },
        };

    private static Task TransformDocumentAsync(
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
            Version = typeof(OpenApiRegistration).Assembly.GetName().Version?.ToString(3)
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
                ["requestId"] = new OpenApiSchema
                {
                    Type = JsonSchemaType.String | JsonSchemaType.Null,
                    Description = "Log reference for an unexpected server error.",
                },
            },
        };
}
