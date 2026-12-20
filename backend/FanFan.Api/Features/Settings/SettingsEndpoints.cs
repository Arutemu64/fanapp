using System.Security.Claims;
using FanFan.Api.Common;
using Microsoft.OpenApi;

namespace FanFan.Api.Features.Settings;

public static class SettingsEndpoints
{
    public static IEndpointRouteBuilder MapSettingsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints
            .MapGet("/config", async (SettingsService service, CancellationToken ct) =>
                TypedResults.Ok(await service.GetPublicConfigAsync(ct))
            )
            .WithTags("Config")
            .WithName("GetPublicConfig")
            .WithSummary("Get public config")
            .WithDescription("Returns the public festival config the SPA needs before login.")
            .AllowAnonymous();

        var settingsGroup = endpoints
            .MapGroup("/settings")
            .WithTags("Settings")
            .RequireAuthorization(AuthorizationPolicies.SettingsManage);

        settingsGroup
            .MapGet("", async (SettingsService service, CancellationToken ct) =>
                TypedResults.Ok(await service.GetSettingsAsync(ct))
            )
            .WithName("GetSettings")
            .WithContract(DescribeMissingSettings)
            .WithSummary("Get festival settings")
            .WithDescription("Returns the current festival settings that organizers can manage.");

        settingsGroup
            .MapPatch(
                "",
                async (
                    HttpContext httpContext,
                    SettingsService service,
                    ClaimsPrincipal user,
                    CancellationToken ct
                ) =>
                {
                    var input =
                        await InputModelBinder.BindAndValidateAsync<UpdateAppSettingsRequest>(
                            httpContext,
                            ct
                        );
                    var actorId = user.FindFirstValue(ClaimTypes.NameIdentifier);
                    await service.UpdateSettingsAsync(input, actorId, ct);
                    return TypedResults.NoContent();
                }
            )
            .Accepts<UpdateAppSettingsRequest>("application/json")
            .Produces(StatusCodes.Status204NoContent)
            .WithName("UpdateSettings")
            .WithContract(DescribeMissingSettings)
            .WithSummary("Update festival settings")
            .WithDescription("Updates festival settings that are available to organizers.");

        return endpoints;
    }

    private static void DescribeMissingSettings(
        OpenApiResponses responses,
        OpenApiDocument? document
    ) =>
        responses.TryAdd(
            "404",
            OpenApiConfiguration.ProblemRefResponse(
                "Settings unavailable.",
                "ProblemDetails",
                document
            )
        );
}
