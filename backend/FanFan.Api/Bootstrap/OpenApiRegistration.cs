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

namespace FanFan.Api.Bootstrap;

internal static class OpenApiRegistration
{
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
        var json = await document.SerializeAsJsonAsync(OpenApiSpecVersion.OpenApi3_1);
        await File.WriteAllTextAsync(output, json + Environment.NewLine);
    }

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
            options.AddSchemaTransformer(OpenApiSchemaTransformer.TransformSchemasAsync);
            options.AddSchemaTransformer(DebugResponses.TransformSchemaAsync);
            options.AddSchemaTransformer(AuthResponses.TransformSchemaAsync);
            options.AddSchemaTransformer(UsersResponses.TransformSchemaAsync);
            options.AddSchemaTransformer(TicketsResponses.TransformSchemaAsync);
            options.AddSchemaTransformer(QuestResponses.TransformSchemaAsync);
            options.AddSchemaTransformer(NotificationsResponses.TransformSchemaAsync);
            options.AddSchemaTransformer(FeedbackResponses.TransformSchemaAsync);
            options.AddSchemaTransformer(ScheduleResponses.TransformSchemaAsync);
            options.AddDocumentTransformer(OpenApiDocumentTransformer.TransformDocumentAsync);
            options.AddOperationTransformer(OpenApiOperationTransformer.TransformOperationAsync);
        });

        return services;
    }
}
