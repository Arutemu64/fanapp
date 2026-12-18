using FanFan.Api.Common;
using FanFan.Api.Features.Auth;

namespace FanFan.Api.Features.Users;

public static class CurrentUserEndpoints
{
    public static IEndpointRouteBuilder MapCurrentUserEndpoints(
        this IEndpointRouteBuilder endpoints
    )
    {
        var me = endpoints.MapGroup("/me").WithTags("Current user").RequireAuthorization();

        me.MapGet("", (CurrentUserService service) => TypedResults.Ok(service.GetCurrentUser()))
            .WithName("get_current_user")
            .WithSummary("Get current user")
            .WithDescription("Retrieves the currently authenticated user's profile information.");

        me.MapPatch(
                "",
                async (HttpContext httpContext, CurrentUserService service, CancellationToken ct) =>
                {
                    var input = await InputModelBinder.BindAndValidateAsync<UpdateCurrentUserInput>(
                        httpContext,
                        ct
                    );
                    await service.UpdateProfileAsync(input, ct);
                    return TypedResults.NoContent();
                }
            )
            .Accepts<UpdateCurrentUserInput>("application/json")
            .Produces(StatusCodes.Status204NoContent)
            .WithName("update_current_user")
            .WithSummary("Update current user")
            .WithDescription("Updates the currently authenticated user's profile information.");

        me.MapGet(
                "/username-suggestion",
                async (CurrentUserService service, CancellationToken ct) =>
                    TypedResults.Ok(await service.SuggestUsernameAsync(ct))
            )
            .WithName("suggest_username")
            .WithSummary("Suggest a username")
            .WithDescription("Generates a random free username for the profile editor to offer.");

        me.MapPatch(
                "/settings",
                async (HttpContext httpContext, CurrentUserService service, CancellationToken ct) =>
                {
                    var input =
                        await InputModelBinder.BindAndValidateAsync<UpdateUserSettingsInput>(
                            httpContext,
                            ct
                        );
                    await service.UpdateSettingsAsync(input, ct);
                    return TypedResults.NoContent();
                }
            )
            .Accepts<UpdateUserSettingsInput>("application/json")
            .Produces(StatusCodes.Status204NoContent)
            .WithName("update_current_user_settings")
            .WithSummary("Update current user settings")
            .WithDescription("Updates the currently authenticated user's profile settings.");

        me.MapPost(
                "/password",
                async (
                    HttpContext httpContext,
                    PasswordAuthService passwords,
                    CancellationToken ct
                ) =>
                {
                    var input = await InputModelBinder.BindAndValidateAsync<ChangePasswordInput>(
                        httpContext,
                        ct
                    );
                    await passwords.ChangePasswordAsync(httpContext, input, ct);
                    return TypedResults.NoContent();
                }
            )
            .Accepts<ChangePasswordInput>("application/json")
            .Produces(StatusCodes.Status204NoContent)
            .WithName("change_current_user_password")
            .WithSummary("Change current user password")
            .WithDescription(
                "Changes the authenticated user's password. Requires the current password for verification when one is already set."
            );

        me.MapPost(
                "/email",
                async (
                    HttpContext httpContext,
                    EmailCodeService emailCodes,
                    CancellationToken ct
                ) =>
                {
                    var input = await InputModelBinder.BindAndValidateAsync<ChangeEmailInput>(
                        httpContext,
                        ct
                    );
                    await emailCodes.RequestEmailChangeAsync(httpContext, input, ct);
                    return TypedResults.NoContent();
                }
            )
            .Accepts<ChangeEmailInput>("application/json")
            .Produces(StatusCodes.Status204NoContent)
            .WithName("change_current_user_email")
            .WithSummary("Change current user email")
            .WithDescription(
                "Sends a confirmation code to the new address. The stored email changes only once that code is confirmed."
            );

        me.MapGet(
                "/connections/{provider}",
                (string provider, HttpContext httpContext, SocialAuthService social) =>
                {
                    var parsed = ParseProviderPathParameter(provider);
                    return social.StartLink(httpContext, parsed);
                }
            )
            .Produces(StatusCodes.Status302Found)
            .WithName("start_account_link")
            .WithSummary("Start account linking")
            .WithDescription(
                "Redirects the browser to the provider's OAuth page to begin linking the account to the current user."
            );

        me.MapDelete(
                "/connections/{provider}",
                async (string provider, CurrentUserService service, CancellationToken ct) =>
                {
                    var parsed = ParseProviderPathParameter(provider);
                    await service.UnlinkSocialAccountAsync(parsed, ct);
                    return TypedResults.NoContent();
                }
            )
            .Produces(StatusCodes.Status204NoContent)
            .WithName("unlink_social_account")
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
            .WithName("enable_vk_notifications")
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
            .WithName("enable_telegram_notifications")
            .WithSummary("Turn on Telegram notifications")
            .WithDescription(
                "Sends a confirmation message through the bot to the current user's linked Telegram account and, if it arrives, turns Telegram notifications on."
            );

        return endpoints;
    }

    internal static SocialProvider ParseProviderPathParameter(string raw)
    {
        if (SocialProvidersCatalog.TryParse(raw, out var provider))
        {
            return provider;
        }

        throw new InputValidationException([
            new ValidationErrorDetail(
                ["path", "provider"],
                "enum",
                new Dictionary<string, object>(StringComparer.Ordinal)
                {
                    ["expected"] = "'telegram' or 'vk'",
                }
            ),
        ]);
    }
}
