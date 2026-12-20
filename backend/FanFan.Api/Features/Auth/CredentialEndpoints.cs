using FanFan.Api.Common;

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

        me.MapGet(
                "/connections/{provider}",
                (string provider, HttpContext httpContext, SocialAuthService social) =>
                {
                    var parsed = SocialProvidersCatalog.ParseProviderPathParameter(provider);
                    return social.StartLink(httpContext, parsed);
                }
            )
            .Produces(StatusCodes.Status302Found)
            .WithName("StartAccountLink")
            .WithContract(AuthResponses.StartSocialLogin)
            .WithSummary("Start account linking")
            .WithDescription(
                "Redirects the browser to the provider's OAuth page to begin linking the account to the current user."
            );
    }
}
