using FanFan.Api.Common;

namespace FanFan.Api.Features.Users;

public static class CurrentUserEndpoints
{
    public static void MapCurrentUserEndpoints(this RouteGroupBuilder me)
    {
        me.MapGet("", (CurrentUserService service) => TypedResults.Ok(service.GetCurrentUser()))
            .WithName("GetCurrentUser")
            .WithSummary("Get current user")
            .WithDescription("Retrieves the currently authenticated user's profile information.");

        me.MapPatch(
                "",
                async (HttpContext httpContext, CurrentUserService service, CancellationToken ct) =>
                {
                    var input =
                        await InputModelBinder.BindAndValidateAsync<UpdateCurrentUserRequest>(
                            httpContext,
                            ct
                        );
                    await service.UpdateProfileAsync(input, ct);
                    return TypedResults.NoContent();
                }
            )
            .Accepts<UpdateCurrentUserRequest>("application/json")
            .Produces(StatusCodes.Status204NoContent)
            .WithName("UpdateCurrentUser")
            .WithContract(UsersResponses.UpdateCurrentUser)
            .WithSummary("Update current user")
            .WithDescription("Updates the currently authenticated user's profile information.");

        me.MapGet(
                "/username-suggestion",
                async (CurrentUserService service, CancellationToken ct) =>
                    TypedResults.Ok(await service.SuggestUsernameAsync(ct))
            )
            .WithName("SuggestUsername")
            .WithSummary("Suggest a username")
            .WithDescription("Generates a random free username for the profile editor to offer.");

        me.MapPatch(
                "/settings",
                async (HttpContext httpContext, CurrentUserService service, CancellationToken ct) =>
                {
                    var input =
                        await InputModelBinder.BindAndValidateAsync<UpdateUserSettingsRequest>(
                            httpContext,
                            ct
                        );
                    await service.UpdateSettingsAsync(input, ct);
                    return TypedResults.NoContent();
                }
            )
            .Accepts<UpdateUserSettingsRequest>("application/json")
            .Produces(StatusCodes.Status204NoContent)
            .WithName("UpdateCurrentUserSettings")
            .WithSummary("Update current user settings")
            .WithDescription("Updates the currently authenticated user's profile settings.");

        me.MapDelete(
                "/connections/{provider}",
                async (string provider, SocialAccountService service, CancellationToken ct) =>
                {
                    var parsed = SocialProvidersCatalog.ParseProviderPathParameter(provider);
                    await service.UnlinkSocialAccountAsync(parsed, ct);
                    return TypedResults.NoContent();
                }
            )
            .Produces(StatusCodes.Status204NoContent)
            .WithName("UnlinkSocialAccount")
            .WithContract(UsersResponses.UnlinkSocialAccount)
            .WithSummary("Unlink social account")
            .WithDescription(
                "Unlinks the provider's account from the currently authenticated user."
            );

        me.MapPost(
                "/connections/vk/notifications",
                async (CurrentUserService service, CancellationToken ct) =>
                {
                    await service.EnableVkNotificationsAsync(ct);
                    return TypedResults.NoContent();
                }
            )
            .Produces(StatusCodes.Status204NoContent)
            .WithName("EnableVkNotifications")
            .WithContract(UsersResponses.EnableVkNotifications)
            .WithSummary("Turn on VK notifications")
            .WithDescription(
                "Asks VK whether its community may message the current user's linked VK account and, if so, turns VK notifications on."
            );

        me.MapPost(
                "/connections/telegram/notifications",
                async (CurrentUserService service, CancellationToken ct) =>
                {
                    await service.EnableTelegramNotificationsAsync(ct);
                    return TypedResults.NoContent();
                }
            )
            .Produces(StatusCodes.Status204NoContent)
            .WithName("EnableTelegramNotifications")
            .WithContract(UsersResponses.EnableVkNotifications)
            .WithSummary("Turn on Telegram notifications")
            .WithDescription(
                "Sends a confirmation message through the bot to the current user's linked Telegram account and, if it arrives, turns Telegram notifications on."
            );
    }
}
