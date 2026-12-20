using FanFan.Api.Common;
using FanFan.Api.Features.Users;

namespace FanFan.Api.Features.Auth;

public static class CredentialEndpoints
{
    public static void MapCredentialEndpoints(this RouteGroupBuilder me)
    {
        me.MapPost(
                "/password",
                async (
                    HttpContext httpContext,
                    SessionService sessions,
                    PasswordAuthService passwords,
                    CancellationToken ct
                ) =>
                {
                    var input = await InputModelBinder.BindAndValidateAsync<ChangePasswordRequest>(
                        httpContext,
                        ct
                    );
                    var token = await passwords.ChangePasswordAsync(input, ct);
                    sessions.SetSessionCookie(httpContext, token);
                    return TypedResults.NoContent();
                }
            )
            .Accepts<ChangePasswordRequest>("application/json")
            .Produces(StatusCodes.Status204NoContent)
            .WithName("ChangeCurrentUserPassword")
            .WithContract(AuthResponses.ChangeCurrentUserPassword)
            .WithSummary("Change current user password")
            .WithDescription(
                "Requires an email address. Use a recent login for setup, or the current password or a recent email-code login for replacement. Revokes other sessions."
            );

        me.MapPost(
                "/email",
                async (
                    HttpContext httpContext,
                    EmailCodeService emailCodes,
                    CancellationToken ct
                ) =>
                {
                    var input = await InputModelBinder.BindAndValidateAsync<ChangeEmailRequest>(
                        httpContext,
                        ct
                    );
                    await emailCodes.RequestEmailChangeAsync(
                        ClientIpResolver.GetClientIp(httpContext),
                        input,
                        ct
                    );
                    return TypedResults.NoContent();
                }
            )
            .Accepts<ChangeEmailRequest>("application/json")
            .Produces(StatusCodes.Status204NoContent)
            .WithName("ChangeCurrentUserEmail")
            .WithContract(AuthResponses.ChangeCurrentUserEmail)
            .WithSummary("Change current user email")
            .WithDescription(
                "Sends a confirmation code to the new address. The stored email changes only once that code is confirmed."
            );

        me.MapPost(
                "/email/confirm",
                async (
                    HttpContext httpContext,
                    SessionService sessions,
                    EmailCodeService emailCodes,
                    CancellationToken ct
                ) =>
                {
                    var input =
                        await InputModelBinder.BindAndValidateAsync<ConfirmEmailCodeRequest>(
                            httpContext,
                            ct
                        );
                    var token = await emailCodes.ConfirmEmailCodeAsync(input, ct);
                    sessions.SetSessionCookie(httpContext, token);
                    return TypedResults.NoContent();
                }
            )
            .Accepts<ConfirmEmailCodeRequest>("application/json")
            .Produces(StatusCodes.Status204NoContent)
            .WithName("ConfirmEmailCode")
            .WithContract(AuthResponses.LoginWithCode)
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
            .Produces(StatusCodes.Status204NoContent)
            .WithName("UnlinkSocialAccount")
            .WithContract(UsersResponses.UnlinkSocialAccount)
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
