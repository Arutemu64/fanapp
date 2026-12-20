using FanFan.Api.Common;
using FanFan.Api.Features.Auth;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;

namespace FanFan.Api.Bootstrap;

internal static class AuthenticationRegistration
{
    public static void AddFanFanAuthentication(this IServiceCollection services)
    {
        services
            .AddAuthentication(SessionAuthenticationHandler.SchemeName)
            .AddScheme<AuthenticationSchemeOptions, SessionAuthenticationHandler>(
                SessionAuthenticationHandler.SchemeName,
                _ => { }
            );

        services.AddSingleton<
            IAuthorizationMiddlewareResultHandler,
            ProblemAuthorizationResultHandler
        >();
        var policies = services.AddAuthorizationBuilder();
        foreach (var permission in Permissions.AllWireValues)
        {
            policies.AddPolicy(AuthorizationPolicies.Prefix + permission, policy =>
                policy.RequireAssertion(ctx =>
                    ProblemAuthorizationResultHandler.HasPermission(ctx.User, permission)
                )
            );
        }
    }
}
