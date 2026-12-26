using FanFan.Api.Common;

namespace FanFan.Api.Features.Auth;

public static class CredentialEndpoints
{
    public static void MapCredentialEndpoints(this RouteGroupBuilder me)
    {
        me.MapPost(
                "/password",
                async (
                    ChangePasswordRequest input,
                    HttpContext httpContext,
                    SessionService sessions,
                    PasswordAuthService passwords,
                    CancellationToken ct
                ) =>
                {
                    var token = await passwords.ChangePasswordAsync(input, ct);
                    sessions.SetSessionCookie(httpContext, token);
                    return TypedResults.NoContent();
                }
            )
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .WithName("ChangeCurrentUserPassword")
            .WithSummary("Change current user password")
            .WithDescription(
                "Requires an email address. Use a recent login for setup, or the current password or a recent email-code login for replacement. Revokes other sessions."
            );

        me.MapPost(
                "/email",
                async (
                    ChangeEmailRequest input,
                    HttpContext httpContext,
                    EmailCodeService emailCodes,
                    CancellationToken ct
                ) =>
                {
                    await emailCodes.RequestEmailChangeAsync(
                        ClientIpResolver.GetClientIp(httpContext),
                        input,
                        ct
                    );
                    return TypedResults.NoContent();
                }
            )
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .WithName("ChangeCurrentUserEmail")
            .WithSummary("Change current user email")
            .WithDescription(
                "Sends a confirmation code to the new address. The stored email changes only once that code is confirmed."
            );

        me.MapPost(
                "/email/confirm",
                async (
                    ConfirmEmailCodeRequest input,
                    HttpContext httpContext,
                    SessionService sessions,
                    EmailCodeService emailCodes,
                    CancellationToken ct
                ) =>
                {
                    var token = await emailCodes.ConfirmEmailCodeAsync(input, ct);
                    sessions.SetSessionCookie(httpContext, token);
                    return TypedResults.NoContent();
                }
            )
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .WithName("ConfirmEmailCode")
            .WithSummary("Confirm user email with code")
            .WithDescription(
                "Confirms the new address in the same recently authenticated session and revokes other sessions."
            );

        me.MapDelete(
                "/connections/{provider}",
                async (
                    string provider,
                    HttpContext httpContext,
                    SocialAuthService service,
                    CancellationToken ct
                ) =>
                {
                    var parsed = SocialProvidersCatalog.ParseProviderPathParameter(provider);
                    await service.UnlinkAsync(httpContext, parsed, ct);
                    return TypedResults.NoContent();
                }
            )
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .WithName("UnlinkSocialAccount")
            .WithSummary("Unlink social account")
            .WithDescription(
                "Unlinks the provider's account from the currently authenticated user."
            );

        me.MapPost(
                "/connections/{provider}",
                (string provider, HttpContext httpContext, SocialAuthService social) =>
                {
                    var parsed = SocialProvidersCatalog.ParseProviderPathParameter(provider);
                    return TypedResults.Ok(social.StartLink(httpContext, parsed));
                }
            )
            .WithName("StartAccountLink")
            .WithSummary("Start account linking")
            .WithDescription(
                "Returns the provider authorization URL to begin linking the account to the current user."
            );
    }
}
