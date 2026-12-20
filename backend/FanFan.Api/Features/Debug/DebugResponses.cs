using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace FanFan.Api.Features.Debug;

internal static class DebugResponses
{
    internal static Task TransformSchemaAsync(
        OpenApiSchema schema,
        OpenApiSchemaTransformerContext context,
        CancellationToken cancellationToken
    )
    {
        var clrType = context.JsonTypeInfo.Type;
        if (
            clrType == typeof(HealthCheckResponse)
            && schema.Properties?["status"] is OpenApiSchema status
        )
        {
            status.Const = "healthy";
        }
        return Task.CompletedTask;
    }
}
