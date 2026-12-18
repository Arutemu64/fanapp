using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Reflection;
using System.Text.Json.Nodes;
using FanFan.Api.Features.Auth;
using FanFan.Api.Features.Debug;
using FanFan.Api.Features.Notifications;
using FanFan.Api.Features.Quest;
using FanFan.Api.Features.Schedule;
using FanFan.Api.Features.Tickets;
using FanFan.Api.Features.Users;
using FanFan.Api.Features.Voting;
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
            options.CreateSchemaReferenceId = typeInfo =>
                typeInfo.Type == typeof(PermissionGrant)
                    ? "Permission"
                    : OpenApiOptions.CreateDefaultSchemaReferenceId(typeInfo);
            options.AddSchemaTransformer(TransformSchemasAsync);
            options.AddDocumentTransformer(TransformDocumentAsync);
            options.AddOperationTransformer(TransformOperationAsync);
        });

        return services;
    }

    private static Task TransformSchemasAsync(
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
        else if (
            clrType == typeof(HealthCheckOutput)
            && schema.Properties?["status"] is OpenApiSchema status
        )
        {
            status.Const = "healthy";
        }
        else if (clrType == typeof(CaptchaChallengeDto) && schema.Properties is not null)
        {
            schema.Properties["challenge"] = new OpenApiSchema
            {
                Type = JsonSchemaType.Object | JsonSchemaType.Null,
                AdditionalPropertiesAllowed = true,
            };
        }
        else if (
            (
                clrType == typeof(CurrentUserDto)
                || clrType == typeof(UserListItemDto)
                || clrType == typeof(UserDetailsDto)
            ) && schema.Properties?["email"] is OpenApiSchema emailProp
        )
        {
            emailProp.Format = "email";
        }
        else if (
            clrType == typeof(GenerateTicketsInput)
            && schema.Properties?["batch_id"] is OpenApiSchema batchIdProp
        )
        {
            TransformInputModelSchema(schema, clrType);
            batchIdProp.Format = "uuid7";
        }
        else if (
            clrType == typeof(AwardQuestPointsInput)
            && schema.Properties?["award_id"] is OpenApiSchema awardIdProp
        )
        {
            TransformInputModelSchema(schema, clrType);
            awardIdProp.Format = "uuid7";
        }
        else if (
            clrType == typeof(SendBroadcastInput)
            && schema.Properties?["mailing_id"] is OpenApiSchema mailingIdProp
        )
        {
            TransformInputModelSchema(schema, clrType);
            mailingIdProp.Format = "uuid7";
        }
        else if (
            clrType == typeof(InvalidScheduleFileProblem)
            && schema.Properties?["code"] is OpenApiSchema code
        )
        {
            code.Const = ErrorCodes.InvalidScheduleFile;
            schema.AdditionalPropertiesAllowed = true;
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

        if (clrType == typeof(ImportScheduleForm))
        {
            schema.Properties["file"] = new OpenApiSchema
            {
                Type = JsonSchemaType.String,
                Format = "binary",
            };
        }

        if (clrType == typeof(UpdateUserSettingsInput))
        {
            if (schema.Properties.ContainsKey("receive_telegram_notifications"))
            {
                schema.Properties["receive_telegram_notifications"] = new FalseConstBooleanSchema();
            }

            if (schema.Properties.ContainsKey("receive_vk_notifications"))
            {
                schema.Properties["receive_vk_notifications"] = new FalseConstBooleanSchema();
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

        if (prop.GetCustomAttribute<RegularExpressionAttribute>() is { } regex)
        {
            target.Pattern = regex.Pattern;
        }
    }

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

    private static Task TransformOperationAsync(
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
                        In: ParameterLocation.Query,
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

        ApplyOperationSpecificResponses(operation, context);

        var takesInput =
            (operation.Parameters is { Count: > 0 }) || operation.RequestBody is not null;
        if (takesInput)
        {
            operation.Responses["422"] = ProblemRefResponse(
                "Request validation error.",
                "ValidationProblem",
                context.Document
            );
        }

        operation.Responses.TryAdd(
            "default",
            ProblemRefResponse("Unexpected error.", "ProblemDetails", context.Document)
        );

        return Task.CompletedTask;
    }

    private static void ApplyOperationSpecificResponses(
        OpenApiOperation operation,
        OpenApiOperationTransformerContext context
    )
    {
        var doc = context.Document;
        var responses = operation.Responses!;

        if (context.Description.RelativePath?.Trim('/') == "settings")
        {
            responses.TryAdd(
                "404",
                ProblemRefResponse("Settings unavailable.", "ProblemDetails", doc)
            );
            return;
        }

        switch (operation.OperationId)
        {
            case "get_schedule":
                foreach (var status in new[] { "200", "304" })
                {
                    if (responses[status] is OpenApiResponse response)
                    {
                        response.Headers = new Dictionary<string, IOpenApiHeader>(
                            StringComparer.Ordinal
                        )
                        {
                            ["ETag"] = StringHeader("Schedule version for If-None-Match."),
                            ["Cache-Control"] = StringHeader(
                                "Revalidate the schedule before reuse."
                            ),
                        };
                    }
                }

                break;
            case "set_current_event":
            case "update_schedule_event":
                responses.TryAdd(
                    "400",
                    ProblemRefResponse("Invalid stage operation.", "ProblemDetails", doc)
                );
                responses.TryAdd(
                    "404",
                    ProblemRefResponse("Event not found.", "ProblemDetails", doc)
                );
                responses.TryAdd("429", RateLimitedProblemResponse(doc));
                break;
            case "clear_current_event":
                responses.TryAdd("429", RateLimitedProblemResponse(doc));
                break;
            case "undo_schedule_change":
            case "delete_subscription":
                responses.TryAdd(
                    "404",
                    ProblemRefResponse("Record not found.", "ProblemDetails", doc)
                );
                break;
            case "create_subscription":
                responses.TryAdd(
                    "404",
                    ProblemRefResponse("Event not found.", "ProblemDetails", doc)
                );
                responses.TryAdd(
                    "409",
                    ProblemRefResponse("Already subscribed.", "ProblemDetails", doc)
                );
                if (responses["201"] is OpenApiResponse created)
                {
                    created.Headers = new Dictionary<string, IOpenApiHeader>(StringComparer.Ordinal)
                    {
                        ["Location"] = StringHeader("Created subscription."),
                    };
                }

                break;
            case "stream_events":
                // The reference contract includes itemSchema even under OpenAPI 3.1.
                responses["200"] = new OpenApiResponse
                {
                    Description = "SSE stream established.",
                    Content = new Dictionary<string, IOpenApiMediaType>(StringComparer.Ordinal)
                    {
                        ["text/event-stream"] = new OpenApiMediaType()
                        {
                            Extensions = new Dictionary<string, IOpenApiExtension>(
                                StringComparer.Ordinal
                            )
                            {
                                ["itemSchema"] = new JsonNodeExtension(
                                    JsonNode.Parse(
                                        """
                                        {"type":"object","properties":{
                                            "data":{"type":"string"},
                                            "event":{"$ref":"#/components/schemas/SSEEventName"},
                                            "id":{"type":"string"},
                                            "retry":{"type":"integer","minimum":0,"format":"int32"}
                                        }}
                                        """
                                    )!
                                ),
                            },
                        },
                    },
                };
                break;
            case "login":
                responses.TryAdd(
                    "401",
                    ProblemRefResponse("Invalid email or password.", "ProblemDetails", doc)
                );
                responses.TryAdd("429", RateLimitedProblemResponse(doc));
                break;

            case "get_captcha_challenge":
                responses.TryAdd("429", RateLimitedProblemResponse(doc));
                break;

            case "request_login_code":
                responses.TryAdd(
                    "403",
                    ProblemRefResponse("Captcha verification failed.", "ProblemDetails", doc)
                );
                responses.TryAdd("429", RateLimitedProblemResponse(doc));
                responses.TryAdd(
                    "502",
                    ProblemRefResponse("The email could not be delivered.", "ProblemDetails", doc)
                );
                break;

            case "login_with_code":
            case "confirm_email_code":
                responses.TryAdd(
                    "400",
                    ProblemRefResponse("Code is invalid or expired.", "ProblemDetails", doc)
                );
                responses.TryAdd(
                    "404",
                    ProblemRefResponse("User not found.", "ProblemDetails", doc)
                );
                responses.TryAdd("429", RateLimitedProblemResponse(doc));
                break;

            case "start_social_login":
            case "start_account_link":
                responses.TryAdd(
                    "303",
                    new OpenApiResponse { Description = "Redirect on provider error." }
                );
                break;

            case "update_current_user":
                responses.TryAdd(
                    "409",
                    ProblemRefResponse("Username already taken.", "ProblemDetails", doc)
                );
                break;

            case "change_current_user_password":
                responses.TryAdd(
                    "400",
                    ProblemRefResponse("Current password is incorrect.", "ProblemDetails", doc)
                );
                responses.TryAdd(
                    "404",
                    ProblemRefResponse("User not found.", "ProblemDetails", doc)
                );
                break;

            case "change_current_user_email":
                responses.TryAdd(
                    "404",
                    ProblemRefResponse("User not found.", "ProblemDetails", doc)
                );
                responses.TryAdd(
                    "409",
                    ProblemRefResponse(
                        "Email already in use by another account.",
                        "ProblemDetails",
                        doc
                    )
                );
                responses.TryAdd("429", RateLimitedProblemResponse(doc));
                break;

            case "unlink_social_account":
                responses.TryAdd(
                    "404",
                    ProblemRefResponse("User not found.", "ProblemDetails", doc)
                );
                responses.TryAdd(
                    "409",
                    ProblemRefResponse(
                        "Cannot remove the user's last remaining sign-in method.",
                        "ProblemDetails",
                        doc
                    )
                );
                break;

            case "enable_vk_notifications":
            case "enable_telegram_notifications":
                responses.TryAdd(
                    "404",
                    ProblemRefResponse("No social account is linked.", "ProblemDetails", doc)
                );
                responses.TryAdd(
                    "409",
                    ProblemRefResponse(
                        "Messenger delivery is not permitted yet.",
                        "ProblemDetails",
                        doc
                    )
                );
                responses.TryAdd(
                    "429",
                    ProblemRefResponse("Checked too recently.", "ProblemDetails", doc)
                );
                break;

            case "link_ticket":
                responses.TryAdd(
                    "404",
                    ProblemRefResponse("Ticket not found.", "ProblemDetails", doc)
                );
                responses.TryAdd(
                    "409",
                    ProblemRefResponse("Ticket cannot be linked.", "ProblemDetails", doc)
                );
                break;

            case "create_ticket_batch":
                responses.TryAdd(
                    "409",
                    ProblemRefResponse(
                        "The batch ID belongs to a different batch.",
                        "ProblemDetails",
                        doc
                    )
                );
                break;

            case "process_tcloud_order":
                responses.TryAdd(
                    "400",
                    ProblemRefResponse("Invalid webhook payload.", "ProblemDetails", doc)
                );
                responses.TryAdd("404", new OpenApiResponse { Description = "Unknown endpoint." });
                break;

            case "get_user":
                responses.TryAdd(
                    "404",
                    ProblemRefResponse("User not found.", "ProblemDetails", doc)
                );
                break;

            case "set_user_role":
            case "grant_user_permission":
            case "revoke_user_permission":
                responses.TryAdd(
                    "400",
                    ProblemRefResponse("Invalid access change.", "ProblemDetails", doc)
                );
                responses.TryAdd(
                    "404",
                    ProblemRefResponse("User not found.", "ProblemDetails", doc)
                );
                break;

            case "request_sync":
                responses.TryAdd(
                    "409",
                    ProblemRefResponse(
                        "A sync for this source is already running.",
                        "ProblemDetails",
                        doc
                    )
                );
                if (
                    responses.TryGetValue("202", out var acceptedRaw)
                    && acceptedRaw is OpenApiResponse accepted
                )
                {
                    accepted.Headers = new Dictionary<string, IOpenApiHeader>(
                        StringComparer.Ordinal
                    )
                    {
                        ["Location"] = StringHeader("The status resource to re-read for progress."),
                    };
                }

                break;

            case "get_voting_nomination":
                responses.TryAdd(
                    "404",
                    ProblemRefResponse("Nomination not found.", "ProblemDetails", doc)
                );
                break;

            case "add_vote":
                responses.TryAdd(
                    "404",
                    ProblemRefResponse("Participant not found.", "ProblemDetails", doc)
                );
                responses.TryAdd(
                    "409",
                    ProblemRefResponse("Already voted in this nomination.", "ProblemDetails", doc)
                );
                if (
                    responses.TryGetValue("201", out var voteCreatedRaw)
                    && voteCreatedRaw is OpenApiResponse voteCreated
                )
                {
                    voteCreated.Headers = new Dictionary<string, IOpenApiHeader>(
                        StringComparer.Ordinal
                    )
                    {
                        ["Location"] = StringHeader("The cast vote."),
                    };
                }

                break;

            case "cancel_vote":
                responses.TryAdd(
                    "404",
                    ProblemRefResponse("No vote found to cancel.", "ProblemDetails", doc)
                );
                break;

            case "set_voting_time_range":
                responses.TryAdd(
                    "404",
                    ProblemRefResponse("Festival settings not found.", "ProblemDetails", doc)
                );
                break;

            case "update_nomination":
                responses.TryAdd(
                    "404",
                    ProblemRefResponse("Nomination not found.", "ProblemDetails", doc)
                );
                break;

            case "get_quest":
            case "list_quest_history":
                responses.TryAdd(
                    "403",
                    ProblemRefResponse("The quest is disabled.", "ProblemDetails", doc)
                );
                break;

            case "get_quest_player":
                responses.TryAdd(
                    "404",
                    ProblemRefResponse("The user does not exist.", "ProblemDetails", doc)
                );
                break;

            case "award_quest_points":
                responses.TryAdd(
                    "404",
                    ProblemRefResponse("The user does not exist.", "ProblemDetails", doc)
                );
                responses.TryAdd(
                    "409",
                    ProblemRefResponse(
                        "The award ID is taken by a different award.",
                        "ProblemDetails",
                        doc
                    )
                );
                break;

            case "cancel_quest_award":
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
                break;

            case "send_test_notification":
                responses.TryAdd("429", RateLimitedProblemResponse(doc));
                break;

            case "send_broadcast":
                responses.TryAdd(
                    "409",
                    ProblemRefResponse(
                        "The mailing ID belongs to a different broadcast.",
                        "ProblemDetails",
                        doc
                    )
                );
                break;

            case "cancel_broadcast":
                responses.TryAdd(
                    "404",
                    ProblemRefResponse("Mailing not found.", "ProblemDetails", doc)
                );
                responses.TryAdd(
                    "409",
                    ProblemRefResponse("Mailing cannot be cancelled.", "ProblemDetails", doc)
                );
                break;

            case "create_push_subscription":
                responses.TryAdd(
                    "409",
                    ProblemRefResponse("Push subscription already exists.", "ProblemDetails", doc)
                );
                break;

            case "delete_push_subscription":
                responses.TryAdd(
                    "404",
                    ProblemRefResponse("No subscription has this endpoint.", "ProblemDetails", doc)
                );
                break;
        }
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

    private static OpenApiHeader StringHeader(string description) =>
        new()
        {
            Description = description,
            Schema = new OpenApiSchema { Type = JsonSchemaType.String },
        };

    private static OpenApiResponse RateLimitedProblemResponse(OpenApiDocument? document) =>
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

    private static OpenApiResponse ProblemRefResponse(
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
            writer.WriteProperty("const", false);
            writer.WriteEndObject();
        }
    }
}
