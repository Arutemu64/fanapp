using FanFan.Api.Common;
using Microsoft.AspNetCore.Mvc;

namespace FanFan.Api.Features.Users;

public static class UserAdminEndpoints
{
    public static IEndpointRouteBuilder MapUserAdminEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var users = endpoints.MapGroup("/users").WithTags("Users");

        var readers = users.MapGroup("").RequireAuthorization(AuthorizationPolicies.UsersRead);
        readers
            .MapGet(
                "",
                async (
                    UserAdminService service,
                    CancellationToken ct,
                    int limit = 20,
                    string? cursor = null,
                    string? q = null,
                    string? role = null,
                    [FromQuery(Name = "has_ticket")] string? hasTicket = null
                ) =>
                    TypedResults.Ok(
                        await service.ListAsync(
                            limit,
                            cursor,
                            q,
                            ParseOptionalRole(role),
                            ParseOptionalBool(hasTicket, "has_ticket"),
                            ct
                        )
                    )
            )
            .WithName("list_users")
            .WithSummary("List users")
            .WithDescription(
                "Newest-first, filterable directory of all users. Requires users:read."
            );

        readers
            .MapGet(
                "/{user_id}",
                async (
                    [FromRoute(Name = "user_id")] Guid userId,
                    UserAdminService service,
                    CancellationToken ct
                ) => TypedResults.Ok(await service.GetAsync(userId, ct))
            )
            .WithName("get_user")
            .WithContract(UsersResponses.GetUser)
            .WithSummary("Get user details")
            .WithDescription(
                "Profile basics, linked external accounts and granted permissions for one user. Requires users:read."
            );

        var managers = users.MapGroup("").RequireAuthorization(AuthorizationPolicies.UsersManage);
        managers
            .MapPut(
                "/{user_id}/role",
                async (
                    [FromRoute(Name = "user_id")] Guid userId,
                    HttpContext httpContext,
                    UserAdminService service,
                    CancellationToken ct
                ) =>
                {
                    var input = await InputModelBinder.BindAndValidateAsync<SetUserRoleBody>(
                        httpContext,
                        ct
                    );
                    await service.SetRoleAsync(userId, input.Role, ct);
                    return TypedResults.NoContent();
                }
            )
            .Accepts<SetUserRoleBody>("application/json")
            .Produces(StatusCodes.Status204NoContent)
            .WithName("set_user_role")
            .WithContract(UsersResponses.SetUserRole)
            .WithSummary("Change a user's role")
            .WithDescription(
                "Sets another user's role. Requires users:manage; an organizer cannot change their own role."
            );

        managers
            .MapDelete(
                "/{user_id}/ticket",
                async (
                    [FromRoute(Name = "user_id")] Guid userId,
                    UserAdminService service,
                    CancellationToken ct
                ) =>
                {
                    await service.UnlinkTicketAsync(userId, ct);
                    return TypedResults.NoContent();
                }
            )
            .Produces(StatusCodes.Status204NoContent)
            .WithName("unlink_user_ticket")
            .WithSummary("Unlink a user's ticket")
            .WithDescription(
                "Frees the user's ticket for linking again. The role is left unchanged. Idempotent. Requires users:manage."
            );

        var superusers = users.MapGroup("").RequireAuthorization(AuthorizationPolicies.Wildcard);
        superusers
            .MapPut(
                "/{user_id}/permissions/{permission}",
                async (
                    [FromRoute(Name = "user_id")] Guid userId,
                    string permission,
                    UserAdminService service,
                    CancellationToken ct
                ) =>
                {
                    var parsed = ParsePermissionPathParameter(permission);
                    await service.SetPermissionAsync(userId, parsed, granted: true, ct);
                    return TypedResults.NoContent();
                }
            )
            .Produces(StatusCodes.Status204NoContent)
            .WithName("grant_user_permission")
            .WithContract(UsersResponses.SetUserRole)
            .WithSummary("Grant a permission")
            .WithDescription(
                "Grants one permission to another user; idempotent. Requires the superuser grant."
            );

        superusers
            .MapDelete(
                "/{user_id}/permissions/{permission}",
                async (
                    [FromRoute(Name = "user_id")] Guid userId,
                    string permission,
                    UserAdminService service,
                    CancellationToken ct
                ) =>
                {
                    var parsed = ParsePermissionPathParameter(permission);
                    await service.SetPermissionAsync(userId, parsed, granted: false, ct);
                    return TypedResults.NoContent();
                }
            )
            .Produces(StatusCodes.Status204NoContent)
            .WithName("revoke_user_permission")
            .WithContract(UsersResponses.SetUserRole)
            .WithSummary("Revoke a permission")
            .WithDescription(
                "Revokes one permission from another user; idempotent. Requires the superuser grant."
            );

        return endpoints;
    }

    private static UserRole? ParseOptionalRole(string? raw)
    {
        if (raw is null)
        {
            return null;
        }

        if (UserRoles.TryParse(raw, out var role))
        {
            return role;
        }

        throw new InputValidationException([
            new ValidationErrorDetail(
                ["query", "role"],
                "enum",
                new Dictionary<string, object>(StringComparer.Ordinal)
            ),
        ]);
    }

    private static bool? ParseOptionalBool(string? raw, string field)
    {
        if (raw is null)
        {
            return null;
        }

        if (bool.TryParse(raw, out var value))
        {
            return value;
        }

        throw new InputValidationException([
            new ValidationErrorDetail(
                ["query", field],
                "bool_parsing",
                new Dictionary<string, object>(StringComparer.Ordinal)
            ),
        ]);
    }

    private static PermissionGrant ParsePermissionPathParameter(string raw)
    {
        if (Permissions.TryParse(raw, out var permission))
        {
            return permission;
        }

        throw new InputValidationException([
            new ValidationErrorDetail(
                ["path", "permission"],
                "enum",
                new Dictionary<string, object>(StringComparer.Ordinal)
            ),
        ]);
    }
}
