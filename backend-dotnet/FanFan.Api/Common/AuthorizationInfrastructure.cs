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

/// <summary>
/// Placeholder no-op authentication handler for Batch 1 until Batch 2 introduces PostgreSQL-backed
/// session cookies. Test hosts can replace or layer a test scheme on top.
/// </summary>
public sealed class SessionPlaceholderAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "SessionCookie";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync() =>
        Task.FromResult(AuthenticateResult.NoResult());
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
