using FanFan.Api.Common;
using Microsoft.AspNetCore.Mvc;

namespace FanFan.Api.Features.Auth;

public static class AuthEndpoints
{
    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var auth = endpoints.MapGroup("/auth").WithTags("Authentication");

        auth.MapPost(
                "/login",
                async (
                    HttpContext httpContext,
                    SessionService sessions,
                    PasswordAuthService passwords,
                    CancellationToken ct
                ) =>
                {
                    var (email, password) = await LoginFormReader.ReadAsync(httpContext, ct);
                    var token = await passwords.LoginAsync(
                        email,
                        password,
                        ClientIpResolver.GetClientIp(httpContext),
                        ct
                    );
                    sessions.SetSessionCookie(httpContext, token);
                    return TypedResults.NoContent();
                }
            )
            .Accepts<LoginRequest>("application/x-www-form-urlencoded")
            .Produces(StatusCodes.Status204NoContent)
            .WithName("Login")
            .WithContract(AuthResponses.Login)
            .WithSummary("Login and create session")
            .WithDescription(
                "Authenticates user with email and password. Sets an HttpOnly cookie with an opaque session id."
            )
            .AllowAnonymous();

        auth.MapGet(
                "/captcha-challenge",
                async (HttpContext httpContext, CaptchaService captcha, CancellationToken ct) =>
                    TypedResults.Ok(
                        await captcha.IssueChallengeAsync(
                            ClientIpResolver.GetClientIp(httpContext),
                            ct
                        )
                    )
            )
            .WithName("GetCaptchaChallenge")
            .WithContract(AuthResponses.GetCaptchaChallenge)
            .WithSummary("Get a captcha challenge")
            .WithDescription(
                "Issues a single-use ALTCHA proof-of-work challenge for the login-code request."
            )
            .AllowAnonymous();

        auth.MapPost(
                "/request-login-code",
                async (
                    HttpContext httpContext,
                    EmailCodeService emailCodes,
                    CancellationToken ct
                ) =>
                {
                    var input = await InputModelBinder.BindAndValidateAsync<LoginCodeRequest>(
                        httpContext,
                        ct
                    );
                    await emailCodes.RequestLoginCodeAsync(
                        ClientIpResolver.GetClientIp(httpContext),
                        input,
                        ct
                    );
                    return TypedResults.NoContent();
                }
            )
            .Accepts<LoginCodeRequest>("application/json")
            .Produces(StatusCodes.Status204NoContent)
            .WithName("RequestLoginCode")
            .WithContract(AuthResponses.RequestLoginCode)
            .WithSummary("Request email login code")
            .WithDescription(
                "Sends a one-time six-digit sign-in code to the requested email address."
            )
            .AllowAnonymous();

        auth.MapPost(
                "/login-with-code",
                async (
                    HttpContext httpContext,
                    SessionService sessions,
                    EmailCodeService emailCodes,
                    CancellationToken ct
                ) =>
                {
                    var input = await InputModelBinder.BindAndValidateAsync<LoginWithCodeRequest>(
                        httpContext,
                        ct
                    );
                    var token = await emailCodes.LoginWithCodeAsync(input, ct);
                    sessions.SetSessionCookie(httpContext, token);
                    return TypedResults.NoContent();
                }
            )
            .Accepts<LoginWithCodeRequest>("application/json")
            .Produces(StatusCodes.Status204NoContent)
            .WithName("LoginWithCode")
            .WithContract(AuthResponses.LoginWithCode)
            .WithSummary("Login with email code")
            .WithDescription("Consumes a one-time email code and sets session cookie.")
            .AllowAnonymous();

        auth.MapPost(
                "/confirm-email-code",
                async (
                    HttpContext httpContext,
                    EmailCodeService emailCodes,
                    CancellationToken ct
                ) =>
                {
                    var input =
                        await InputModelBinder.BindAndValidateAsync<ConfirmEmailCodeRequest>(
                            httpContext,
                            ct
                        );
                    await emailCodes.ConfirmEmailCodeAsync(input, ct);
                    return TypedResults.NoContent();
                }
            )
            .Accepts<ConfirmEmailCodeRequest>("application/json")
            .Produces(StatusCodes.Status204NoContent)
            .RequireAuthorization()
            .WithName("ConfirmEmailCode")
            .WithContract(AuthResponses.LoginWithCode)
            .WithSummary("Confirm user email with code")
            .WithDescription(
                "Confirms the new email address using a one-time code received at that address."
            );

        auth.MapPost(
                "/logout",
                async (HttpContext httpContext, SessionService sessions, CancellationToken ct) =>
                {
                    await sessions.LogoutAsync(httpContext, ct);
                    return TypedResults.NoContent();
                }
            )
            .Produces(StatusCodes.Status204NoContent)
            .WithName("Logout")
            .WithSummary("Logout user")
            .WithDescription(
                "Clears session cookie and deletes the server-side session; also emits Clear-Site-Data so the browser drops cookies itself."
            )
            .AllowAnonymous();

        auth.MapGet("/oauth/providers", (SocialAuthService social) =>
                TypedResults.Ok(social.ListEnabledProviders())
            )
            .WithName("ListOauthProviders")
            .WithSummary("List enabled social login providers")
            .WithDescription(
                "Returns the social login providers this deployment offers, in display order."
            )
            .AllowAnonymous();

        auth.MapGet(
                "/oauth/{provider}/start",
                (
                    string provider,
                    string? next,
                    HttpContext httpContext,
                    SocialAuthService social
                ) =>
                {
                    var parsed = SocialProvidersCatalog.ParseProviderPathParameter(provider);
                    return social.StartLogin(httpContext, parsed, next);
                }
            )
            .Produces(StatusCodes.Status302Found)
            .WithName("StartSocialLogin")
            .WithContract(AuthResponses.StartSocialLogin)
            .WithSummary("Start social login")
            .WithDescription(
                "Redirects the browser to the provider's OAuth page to begin signing in."
            )
            .AllowAnonymous();

        auth.MapGet(
                "/oauth/{provider}/callback",
                async (
                    string provider,
                    HttpContext httpContext,
                    SocialAuthService social,
                    CancellationToken ct
                ) =>
                {
                    var parsed = SocialProvidersCatalog.ParseProviderPathParameter(provider);
                    return await social.FinishCallbackAsync(httpContext, parsed, ct);
                }
            )
            .Produces(StatusCodes.Status303SeeOther)
            .WithName("OauthCallback")
            .WithSummary("Finish a social login or account link")
            .WithDescription(
                "OAuth callback shared by both flows; intent comes from the OAuth state cookie."
            )
            .AllowAnonymous();

        return endpoints;
    }
}
