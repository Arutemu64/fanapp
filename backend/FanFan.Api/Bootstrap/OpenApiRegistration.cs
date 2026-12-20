using FanFan.Api.Common;
using FanFan.Api.Features.Auth;
using FanFan.Api.Features.Debug;
using FanFan.Api.Features.Feedback;
using FanFan.Api.Features.Notifications;
using FanFan.Api.Features.Quest;
using FanFan.Api.Features.Schedule;
using FanFan.Api.Features.Tickets;
using FanFan.Api.Features.Users;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;
using static FanFan.Api.Common.OpenApiConfiguration;

namespace FanFan.Api.Bootstrap;

internal static class OpenApiRegistration
{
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
            options.AddSchemaTransformer(DebugResponses.TransformSchemaAsync);
            options.AddSchemaTransformer(AuthResponses.TransformSchemaAsync);
            options.AddSchemaTransformer(UsersResponses.TransformSchemaAsync);
            options.AddSchemaTransformer(TicketsResponses.TransformSchemaAsync);
            options.AddSchemaTransformer(QuestResponses.TransformSchemaAsync);
            options.AddSchemaTransformer(NotificationsResponses.TransformSchemaAsync);
            options.AddSchemaTransformer(FeedbackResponses.TransformSchemaAsync);
            options.AddSchemaTransformer(ScheduleResponses.TransformSchemaAsync);
            options.AddDocumentTransformer(TransformDocumentAsync);
            options.AddOperationTransformer(TransformOperationAsync);
        });

        return services;
    }
}
