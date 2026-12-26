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
                async (
                    UpdateCurrentUserRequest input,
                    CurrentUserService service,
                    CancellationToken ct
                ) =>
                {
                    await service.UpdateProfileAsync(input, ct);
                    return TypedResults.NoContent();
                }
            )
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("UpdateCurrentUser")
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
                async (
                    UpdateUserSettingsRequest input,
                    CurrentUserService service,
                    CancellationToken ct
                ) =>
                {
                    await service.UpdateSettingsAsync(input, ct);
                    return TypedResults.NoContent();
                }
            )
            .WithName("UpdateCurrentUserSettings")
            .WithSummary("Update current user settings")
            .WithDescription("Updates the currently authenticated user's profile settings.");

        me.MapPost(
                "/connections/vk/notifications",
                async (CurrentUserService service, CancellationToken ct) =>
                {
                    await service.EnableVkNotificationsAsync(ct);
                    return TypedResults.NoContent();
                }
            )
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .WithName("EnableVkNotifications")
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
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .WithName("EnableTelegramNotifications")
            .WithSummary("Turn on Telegram notifications")
            .WithDescription(
                "Sends a confirmation message through the bot to the current user's linked Telegram account and, if it arrives, turns Telegram notifications on."
            );
    }
}
