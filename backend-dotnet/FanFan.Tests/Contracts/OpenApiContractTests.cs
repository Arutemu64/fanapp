using System.Net.Http.Json;
using System.Text.Json;
using FanFan.Api.Configuration;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Wolverine;
using Xunit;

namespace FanFan.Tests;

public sealed class OpenApiContractTests
{
    [Fact]
    public async Task ImplementedOperationsMatchReferenceContract()
    {
        await using var root = new WebApplicationFactory<Program>();
        await using var app = root.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
            {
                services.DisableAllWolverineMessagePersistence();
                services.PostConfigure<DatabaseOptions>(options =>
                {
                    options.MigrateOnStartup = false;
                    options.Password = "test";
                });
            })
        );
        using var client = app.CreateClient();
        var document = await client.GetFromJsonAsync<JsonElement>("/openapi/v1.json");
        using var reference = JsonDocument.Parse(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "openapi.json"))
        );
        CompareModels(reference.RootElement, document);
        CompareOperations(
            reference.RootElement.GetProperty("paths"),
            document.GetProperty("paths")
        );
    }

    private static void CompareModels(JsonElement reference, JsonElement document)
    {
        var schemas = document.GetProperty("components").GetProperty("schemas");
        var expected = reference.GetProperty("components").GetProperty("schemas");

        string[] enumModels =
        [
            "InvalidScheduleFileReason",
            "ScheduleEntryType",
            "ScheduleChangeType",
            "SSEEventName",
            "UserRole",
            "Permission",
            "SocialProvider",
            "SyncSource",
            "SyncRunStatus",
            "VotingStatus",
            "MailingStatus",
            "NotificationType",
            "FestEngineWebhookStatus",
        ];
        foreach (var enumModel in enumModels)
        {
            var actualEnum = schemas.GetProperty(enumModel);
            var expectedEnum = expected.GetProperty(enumModel);
            Assert.Equal(Text(expectedEnum, "type"), Text(actualEnum, "type"));
            Assert.Equal(Names(expectedEnum, "enum"), Names(actualEnum, "enum"));
        }

        string[] objectModels =
        [
            "ScheduleDTO",
            "ScheduleSettingsDTO",
            "UpdateScheduleSettingsInput",
            "SetCurrentScheduleEventBody",
            "UpdateScheduleEventBody",
            "ScheduleChangeEntryDTO",
            "ScheduleChangeFullDTO",
            "UserRefDTO",
            "ListScheduleChangesOutput",
            "SubscriptionEventDTO",
            "SubscriptionFullDTO",
            "ListSubscriptionsOutput",
            "CreateSubscriptionInput",
            "CreateSubscriptionOutput",
            "InvalidScheduleFileProblem",
            "ImportScheduleForm",
            "PublicConfigDTO",
            "PublicDeploymentDTO",
            "PublicNotificationsDTO",
            "AppSettingsDTO",
            "UpdateAppSettingsInput",
            "HealthCheckOutput",
            "CaptchaChallengeDTO",
            "ChangeEmailInput",
            "ChangePasswordInput",
            "ConfirmEmailCodeInput",
            "CurrentUserDTO",
            "EmailPasswordLoginForm",
            "LoginWithCodeInput",
            "OAuthProvidersOutput",
            "RequestLoginCodeBody",
            "UpdateCurrentUserInput",
            "UpdateUserSettingsInput",
            "UserSettingsDTO",
            "UserSocialIdentityDTO",
            "UserTicketDTO",
            "UsernameSuggestionDTO",
            "LinkTicketInput",
            "ListTicketsOutput",
            "TicketListItemDTO",
            "GenerateTicketsInput",
            "GenerateTicketsOutput",
            "TCloudEventRolesOutput",
            "SetTCloudEventRolesInput",
            "TCloudEventRoleDTO",
            "TCloudWebhookPayload",
            "TCloudWebhookOrderRef",
            "TCloudWebhookResponse",
            "ListUsersOutput",
            "UserListItemDTO",
            "UserDetailsDTO",
            "UserSocialLinkDTO",
            "SetUserRoleBody",
            "ListSyncSourcesOutput",
            "SyncSourceStatusDTO",
            "SyncRunDTO",
            "GetVotingStatusOutput",
            "ListVotingNominationsOutput",
            "NominationVotingDTO",
            "NominationVoteDTO",
            "GetVotingNominationOutput",
            "ParticipantFullDTO",
            "ParticipantVoteDTO",
            "AddVoteInput",
            "AddVoteOutput",
            "GetVotingDashboardOutput",
            "VotingDashboardNominationDTO",
            "ContenderDTO",
            "SetVotingTimeRangeInput",
            "UpdateNominationBody",
            "DrawVotingContestWinnerOutput",
            "UserBaseDTO",
            "GetQuestOutput",
            "LeaderboardEntryDTO",
            "QuestPlayerDTO",
            "ListQuestHistoryOutput",
            "QuestHistoryItemDTO",
            "FindQuestPlayersOutput",
            "AwardQuestPointsInput",
            "AwardQuestPointsOutput",
            "ListQuestAwardsOutput",
            "QuestAwardItemDTO",
            "NotificationDTO",
            "ListUserNotificationsOutput",
            "UnreadNotificationsCountOutput",
            "MarkNotificationsReadInput",
            "SendBroadcastInput",
            "SendBroadcastOutput",
            "MailingDTO",
            "ListBroadcastsOutput",
            "CreatePushSubscriptionInput",
            "CheckPushSubscriptionInput",
            "CheckPushSubscriptionOutput",
            "DeletePushSubscriptionInput",
            "FeedbackDTO",
            "ListFeedbackOutput",
            "SubmitFeedbackInput",
            "SubmitFeedbackOutput",
            "FestEngineEvent",
            "FestEngineEventData",
            "FestEngineRow",
            "FestEngineWebhookResponse",
        ];

        foreach (var model in objectModels)
        {
            var actualName = model.Replace("DTO", "Dto", StringComparison.Ordinal);
            var actual = schemas.GetProperty(actualName);
            var contract = expected.GetProperty(model);
            Assert.Equal(Text(contract, "type"), Text(actual, "type"));
            if (
                contract.TryGetProperty("additionalProperties", out var addProps)
                && addProps.ValueKind is JsonValueKind.True or JsonValueKind.False
            )
            {
                // JSON Schema allows additional properties by default.
                var allowsExtra =
                    !actual.TryGetProperty("additionalProperties", out var extra)
                    || extra.GetBoolean();
                Assert.Equal(addProps.GetBoolean(), allowsExtra);
            }

            Assert.Equal(Names(contract, "required"), Names(actual, "required"));
            Assert.Equal(Names(contract, "properties"), Names(actual, "properties"));
            foreach (var field in contract.GetProperty("properties").EnumerateObject())
            {
                var property = actual.GetProperty("properties").GetProperty(field.Name);
                Assert.Equal(
                    Types(field.Value).Order(StringComparer.Ordinal),
                    Types(property).Order(StringComparer.Ordinal)
                );
                Assert.Equal(Format(field.Value), Format(property));
                Assert.Equal(RawJson(field.Value, "const"), RawJson(property, "const"));
                Assert.Equal(Text(field.Value, "pattern"), Text(property, "pattern"));
                Assert.Equal(Limit(field.Value, "minLength"), Limit(property, "minLength"));
                Assert.Equal(Limit(field.Value, "maxLength"), Limit(property, "maxLength"));
                if (model == "UpdateAppSettingsInput")
                {
                    Assert.Equal(Limit(field.Value, "minimum"), Limit(property, "minimum"));
                    Assert.Equal(Limit(field.Value, "maximum"), Limit(property, "maximum"));
                }
            }
        }
    }

    private static void CompareOperations(JsonElement reference, JsonElement paths)
    {
        var implementedRoutes = reference
            .EnumerateObject()
            .Select(p => p.Name)
            .Where(name =>
                name is "/events" or "/config" or "/settings" or "/debug/health"
                || name.StartsWith("/schedule", StringComparison.Ordinal)
                || name.StartsWith("/auth/", StringComparison.Ordinal)
                || name.StartsWith("/me", StringComparison.Ordinal)
                || name.StartsWith("/tickets", StringComparison.Ordinal)
                || name == "/ticket-batches"
                || name == "/webhooks/tcloud/{token}"
                || name == "/webhooks/festengine"
                || name == "/feedback"
                || name.StartsWith("/users", StringComparison.Ordinal)
                || name.StartsWith("/sync/", StringComparison.Ordinal)
                || name.StartsWith("/voting/", StringComparison.Ordinal)
                || name == "/quest"
                || name.StartsWith("/quest/", StringComparison.Ordinal)
                || name == "/notifications"
                || name.StartsWith("/notifications/", StringComparison.Ordinal)
                || name == "/push-subscriptions"
                || name.StartsWith("/push-subscriptions/", StringComparison.Ordinal)
            )
            .ToArray();

        foreach (var route in implementedRoutes)
        {
            foreach (var method in reference.GetProperty(route).EnumerateObject())
            {
                var operation = paths.GetProperty(route).GetProperty(method.Name);
                Assert.Equal(
                    method.Value.GetProperty("operationId").GetString(),
                    operation.GetProperty("operationId").GetString()
                );
                if (method.Value.TryGetProperty("parameters", out var expectedParams))
                {
                    var actualParams = operation
                        .GetProperty("parameters")
                        .EnumerateArray()
                        .ToDictionary(
                            p => p.GetProperty("name").GetString()!,
                            StringComparer.Ordinal
                        );
                    foreach (var expectedParam in expectedParams.EnumerateArray())
                    {
                        var paramName = expectedParam.GetProperty("name").GetString()!;
                        Assert.True(
                            actualParams.TryGetValue(paramName, out var actualParam),
                            $"{route} {method.Name} missing parameter {paramName}"
                        );
                        Assert.Equal(
                            expectedParam.GetProperty("in").GetString(),
                            actualParam.GetProperty("in").GetString()
                        );
                        Assert.Equal(
                            expectedParam.TryGetProperty("required", out var expReq)
                                && expReq.GetBoolean(),
                            actualParam.TryGetProperty("required", out var actReq)
                                && actReq.GetBoolean()
                        );
                        Assert.Equal(
                            Types(expectedParam.GetProperty("schema"))
                                .Order(StringComparer.Ordinal),
                            Types(actualParam.GetProperty("schema")).Order(StringComparer.Ordinal)
                        );
                    }
                }

                if (method.Value.TryGetProperty("requestBody", out var body))
                {
                    var request = operation.GetProperty("requestBody");
                    Assert.Equal(
                        body.GetProperty("required").GetBoolean(),
                        request.GetProperty("required").GetBoolean()
                    );
                    CompareContent(body, request);
                }

                Assert.Equal(Names(method.Value, "responses"), Names(operation, "responses"));
                foreach (var response in method.Value.GetProperty("responses").EnumerateObject())
                {
                    var actualResponse = operation
                        .GetProperty("responses")
                        .GetProperty(response.Name);
                    CompareContent(response.Value, actualResponse);
                    if (response.Value.TryGetProperty("headers", out var expectedHeaders))
                    {
                        Assert.Equal(
                            Names(expectedHeaders),
                            Names(actualResponse.GetProperty("headers"))
                        );
                    }
                }
            }
        }
    }

    private static void CompareContent(JsonElement expected, JsonElement actual)
    {
        Assert.Equal(Names(expected, "content"), Names(actual, "content"));
        foreach (var media in Names(expected, "content"))
        {
            if (media == "text/event-stream")
            {
                Assert.True(
                    JsonElement.DeepEquals(
                        expected.GetProperty("content").GetProperty(media),
                        actual.GetProperty("content").GetProperty(media)
                    )
                );
                continue;
            }

            var contract = expected.GetProperty("content").GetProperty(media).GetProperty("schema");
            var schema = actual.GetProperty("content").GetProperty(media).GetProperty("schema");
            Assert.Equal(Reference(contract), Reference(schema));
        }
    }

    private static string[] Names(JsonElement schema, string? key = null)
    {
        JsonElement value;
        if (key is null)
        {
            value = schema;
        }
        else if (!schema.TryGetProperty(key, out value))
        {
            return [];
        }

        var names =
            value.ValueKind == JsonValueKind.Array
                ? value.EnumerateArray().Select(item => item.GetString()!)
                : value.EnumerateObject().Select(item => item.Name);
        return names.Order(StringComparer.Ordinal).ToArray();
    }

    private static string Reference(JsonElement schema) =>
        schema.GetProperty("$ref").GetString()!.Replace("DTO", "Dto", StringComparison.Ordinal);

    // Python emits nullable fields as anyOf, ASP.NET Core uses a type array or oneOf.
    private static IEnumerable<string> Types(JsonElement schema)
    {
        if (
            schema.TryGetProperty("anyOf", out var alternatives)
            || schema.TryGetProperty("oneOf", out alternatives)
        )
        {
            return alternatives.EnumerateArray().SelectMany(Types);
        }

        if (schema.TryGetProperty("$ref", out _))
        {
            return [Reference(schema)];
        }

        if (schema.TryGetProperty("items", out var items))
        {
            var array = "array:" + string.Join(",", Types(items).Order(StringComparer.Ordinal));
            return schema.GetProperty("type").ValueKind == JsonValueKind.Array
                ? Names(schema, "type").Select(type => type == "array" ? array : type)
                : [array];
        }

        return schema.GetProperty("type").ValueKind == JsonValueKind.Array
            ? Names(schema, "type")
            : [schema.GetProperty("type").GetString()!];
    }

    private static string? Format(JsonElement schema) =>
        schema.TryGetProperty("anyOf", out var alternatives)
        || schema.TryGetProperty("oneOf", out alternatives)
            ? alternatives
                .EnumerateArray()
                .Select(Format)
                .SingleOrDefault(value => value is not null)
            : Text(schema, "format");

    private static string? Text(JsonElement schema, string key)
    {
        if (schema.TryGetProperty(key, out var value))
        {
            return value.GetString();
        }

        if (
            schema.TryGetProperty("anyOf", out var alternatives)
            || schema.TryGetProperty("oneOf", out alternatives)
        )
        {
            return alternatives
                .EnumerateArray()
                .Select(item => Text(item, key))
                .SingleOrDefault(v => v is not null);
        }

        return null;
    }

    private static string? RawJson(JsonElement schema, string key) =>
        schema.TryGetProperty(key, out var value) ? value.GetRawText() : null;

    private static decimal? Limit(JsonElement schema, string key)
    {
        if (schema.TryGetProperty(key, out var value))
        {
            return value.GetDecimal();
        }

        if (
            schema.TryGetProperty("anyOf", out var alternatives)
            || schema.TryGetProperty("oneOf", out alternatives)
        )
        {
            return alternatives
                .EnumerateArray()
                .Select(item => Limit(item, key))
                .SingleOrDefault(v => v is not null);
        }

        return null;
    }
}
