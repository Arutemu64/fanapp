using System.Security.Claims;
using FanFan.Api.Common;

namespace FanFan.Api.Features.Settings;

public static class SettingsEndpoints
{
    public static IEndpointRouteBuilder MapSettingsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints
            .MapGet("/config", async (PublicConfigCache cache, CancellationToken ct) =>
                TypedResults.Ok(await cache.ReadAsync(ct))
            )
            .WithTags("Config")
            .WithName("GetPublicConfig")
            .WithSummary("Get public config")
            .WithDescription("Returns the public festival config the SPA needs before login.")
            .AllowAnonymous();

        var settingsGroup = endpoints
            .MapGroup("/settings")
            .WithTags("Settings")
            .RequireAuthorization(AuthorizationPolicies.SettingsManage)
            .ProducesProblem(StatusCodes.Status404NotFound);

        settingsGroup
            .MapGet("", async (SettingsService service, CancellationToken ct) =>
                TypedResults.Ok(await service.GetSettingsAsync(ct))
            )
            .WithName("GetSettings")
            .WithSummary("Get festival settings")
            .WithDescription("Returns the current festival settings that organizers can manage.");

        settingsGroup
            .MapPatch(
                "",
                async (
                    UpdateAppSettingsRequest input,
                    SettingsService service,
                    ClaimsPrincipal user,
                    CancellationToken ct
                ) =>
                {
                    var actorId = user.FindFirstValue(ClaimTypes.NameIdentifier);
                    await service.UpdateSettingsAsync(input, actorId, ct);
                    return TypedResults.NoContent();
                }
            )
            .WithName("UpdateSettings")
            .WithSummary("Update festival settings")
            .WithDescription("Updates festival settings that are available to organizers.");

        return endpoints;
    }
}
