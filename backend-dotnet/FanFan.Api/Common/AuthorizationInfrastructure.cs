using FanFan.Api.Features.Auth;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.Extensions.Options;

namespace FanFan.Api.Common;

public static class Permissions
{
    public const string ClaimType = "permission";
    public const string Wildcard = "*";
    public const string SettingsManage = "settings:manage";
}

public static class AuthorizationPolicies
{
    public const string SettingsManage = "Permission:" + Permissions.SettingsManage;
}

public sealed class SessionAuthenticationHandler(
    Sessions sessions,
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "SessionCookie";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var account = await sessions.ReadAsync(Context);
        if (account is null)
        {
            return AuthenticateResult.NoResult();
        }

        var identity = new ClaimsIdentity(SchemeName);
        identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, account.Id.ToString()));
        identity.AddClaim(new Claim(ClaimTypes.Role, account.Role));
        foreach (var permission in account.Permissions)
        {
            identity.AddClaim(new Claim(Permissions.ClaimType, permission));
        }

        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName));
    }
}

/// <summary>
/// Renders 401 and 403 authorization rejections as RFC 9457 ProblemDetails JSON.
/// </summary>
public sealed class ProblemAuthorizationResultHandler : IAuthorizationMiddlewareResultHandler
{
    private readonly AuthorizationMiddlewareResultHandler _fallback = new();

    public async Task HandleAsync(
        RequestDelegate next,
        HttpContext context,
        AuthorizationPolicy policy,
        PolicyAuthorizationResult authorizeResult)
    {
        if (authorizeResult.Challenged)
        {
            await ProblemResponseWriter.WriteAsync(
                context,
                StatusCodes.Status401Unauthorized,
                ErrorCodes.UserNotAuthenticated,
                cancellationToken: context.RequestAborted);
            return;
        }

        if (authorizeResult.Forbidden)
        {
            await ProblemResponseWriter.WriteAsync(
                context,
                StatusCodes.Status403Forbidden,
                ErrorCodes.AccessDenied,
                cancellationToken: context.RequestAborted);
            return;
        }

        await _fallback.HandleAsync(next, context, policy, authorizeResult);
    }

    public static bool HasPermission(ClaimsPrincipal user, string permission) =>
        user.Identity?.IsAuthenticated == true &&
        user.Claims.Any(c =>
            c.Type == Permissions.ClaimType &&
            (c.Value == permission || c.Value == Permissions.Wildcard));
}
