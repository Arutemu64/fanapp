using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json.Serialization;
using FanFan.Api.Features.Auth;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.Extensions.Options;

namespace FanFan.Api.Common;

public enum UserRole
{
    [JsonStringEnumMemberName("visitor")]
    Visitor,

    [JsonStringEnumMemberName("participant")]
    Participant,

    [JsonStringEnumMemberName("volunteer")]
    Volunteer,

    [JsonStringEnumMemberName("organizer")]
    Organizer,
}

public enum SocialProvider
{
    [JsonStringEnumMemberName("telegram")]
    Telegram,

    [JsonStringEnumMemberName("vk")]
    Vk,
}

public enum PermissionGrant
{
    [JsonStringEnumMemberName("*")]
    Wildcard,

    [JsonStringEnumMemberName("schedule:manage")]
    ScheduleManage,

    [JsonStringEnumMemberName("schedule:setup")]
    ScheduleSetup,

    [JsonStringEnumMemberName("notifications:send")]
    NotificationsSend,

    [JsonStringEnumMemberName("settings:manage")]
    SettingsManage,

    [JsonStringEnumMemberName("tickets:manage")]
    TicketsManage,

    [JsonStringEnumMemberName("sync:run")]
    SyncRun,

    [JsonStringEnumMemberName("demo:seed")]
    DemoSeed,

    [JsonStringEnumMemberName("feedback:read")]
    FeedbackRead,

    [JsonStringEnumMemberName("voting:manage")]
    VotingManage,

    [JsonStringEnumMemberName("users:read")]
    UsersRead,

    [JsonStringEnumMemberName("users:manage")]
    UsersManage,

    [JsonStringEnumMemberName("quest:award")]
    QuestAward,

    [JsonStringEnumMemberName("quest:manage")]
    QuestManage,
}

public static class Permissions
{
    public const string ClaimType = "permission";
    public const string Wildcard = "*";
    public const string ScheduleManage = "schedule:manage";
    public const string ScheduleSetup = "schedule:setup";
    public const string NotificationsSend = "notifications:send";
    public const string SettingsManage = "settings:manage";
    public const string TicketsManage = "tickets:manage";
    public const string SyncRun = "sync:run";
    public const string UsersRead = "users:read";
    public const string UsersManage = "users:manage";
    public const string VotingManage = "voting:manage";
    public const string QuestAward = "quest:award";
    public const string QuestManage = "quest:manage";

    private static readonly Dictionary<string, PermissionGrant> ByWireValue = new(
        StringComparer.Ordinal
    )
    {
        ["*"] = PermissionGrant.Wildcard,
        ["schedule:manage"] = PermissionGrant.ScheduleManage,
        ["schedule:setup"] = PermissionGrant.ScheduleSetup,
        ["notifications:send"] = PermissionGrant.NotificationsSend,
        ["settings:manage"] = PermissionGrant.SettingsManage,
        ["tickets:manage"] = PermissionGrant.TicketsManage,
        ["sync:run"] = PermissionGrant.SyncRun,
        ["demo:seed"] = PermissionGrant.DemoSeed,
        ["feedback:read"] = PermissionGrant.FeedbackRead,
        ["voting:manage"] = PermissionGrant.VotingManage,
        ["users:read"] = PermissionGrant.UsersRead,
        ["users:manage"] = PermissionGrant.UsersManage,
        ["quest:award"] = PermissionGrant.QuestAward,
        ["quest:manage"] = PermissionGrant.QuestManage,
    };

    private static readonly Dictionary<PermissionGrant, string> ToWireMap =
        ByWireValue.ToDictionary(kvp => kvp.Value, kvp => kvp.Key);

    public static IReadOnlyCollection<string> AllWireValues => ByWireValue.Keys;

    public static string ToWireValue(PermissionGrant permission) => ToWireMap[permission];

    public static bool TryParse(string? raw, out PermissionGrant permission)
    {
        if (raw is not null && ByWireValue.TryGetValue(raw, out permission))
        {
            return true;
        }

        permission = default;
        return false;
    }
}

public static class UserRoles
{
    public static string ToWireValue(UserRole role) =>
        role switch
        {
            UserRole.Visitor => "visitor",
            UserRole.Participant => "participant",
            UserRole.Volunteer => "volunteer",
            UserRole.Organizer => "organizer",
            _ => throw new ArgumentOutOfRangeException(nameof(role), role, "Unknown role."),
        };

    public static bool TryParse(string? raw, out UserRole role)
    {
        switch (raw)
        {
            case "visitor":
                role = UserRole.Visitor;
                return true;
            case "participant":
                role = UserRole.Participant;
                return true;
            case "volunteer":
                role = UserRole.Volunteer;
                return true;
            case "organizer":
                role = UserRole.Organizer;
                return true;
            default:
                role = default;
                return false;
        }
    }
}

public static class SocialProvidersCatalog
{
    public static string ToWireValue(SocialProvider provider) =>
        provider switch
        {
            SocialProvider.Telegram => "telegram",
            SocialProvider.Vk => "vk",
            _ => throw new ArgumentOutOfRangeException(
                nameof(provider),
                provider,
                "Unknown provider."
            ),
        };

    public static bool TryParse(string? raw, out SocialProvider provider)
    {
        switch (raw)
        {
            case "telegram":
                provider = SocialProvider.Telegram;
                return true;
            case "vk":
                provider = SocialProvider.Vk;
                return true;
            default:
                provider = default;
                return false;
        }
    }
}

public static class AuthorizationPolicies
{
    public const string SettingsManage = "Permission:" + Permissions.SettingsManage;
    public const string ScheduleManage = "Permission:" + Permissions.ScheduleManage;
    public const string ScheduleSetup = "Permission:" + Permissions.ScheduleSetup;
    public const string NotificationsSend = "Permission:" + Permissions.NotificationsSend;
    public const string TicketsManage = "Permission:" + Permissions.TicketsManage;
    public const string SyncRun = "Permission:" + Permissions.SyncRun;
    public const string UsersRead = "Permission:" + Permissions.UsersRead;
    public const string UsersManage = "Permission:" + Permissions.UsersManage;
    public const string VotingManage = "Permission:" + Permissions.VotingManage;
    public const string QuestAward = "Permission:" + Permissions.QuestAward;
    public const string QuestManage = "Permission:" + Permissions.QuestManage;
    public const string Wildcard = "Permission:" + Permissions.Wildcard;
}

public sealed class SessionAuthenticationHandler(
    SessionService sessions,
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder
) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "SessionCookie";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var user = await sessions.AuthenticateAsync(Context, Context.RequestAborted);
        if (user is null)
        {
            return AuthenticateResult.NoResult();
        }

        var identity = new ClaimsIdentity(SchemeName);
        identity.AddClaim(new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()));
        identity.AddClaim(new Claim(ClaimTypes.Role, user.Role));
        foreach (var grant in user.Permissions)
        {
            identity.AddClaim(new Claim(Permissions.ClaimType, grant.Permission));
        }

        return AuthenticateResult.Success(
            new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)
        );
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
        PolicyAuthorizationResult authorizeResult
    )
    {
        if (authorizeResult.Challenged)
        {
            await ProblemResponseWriter.WriteAsync(
                context,
                StatusCodes.Status401Unauthorized,
                ErrorCodes.UserNotAuthenticated,
                cancellationToken: context.RequestAborted
            );
            return;
        }

        if (authorizeResult.Forbidden)
        {
            await ProblemResponseWriter.WriteAsync(
                context,
                StatusCodes.Status403Forbidden,
                ErrorCodes.AccessDenied,
                cancellationToken: context.RequestAborted
            );
            return;
        }

        await _fallback.HandleAsync(next, context, policy, authorizeResult);
    }

    public static bool HasPermission(ClaimsPrincipal user, string permission) =>
        user.Identity?.IsAuthenticated == true
        && user.Claims.Any(c =>
            c.Type == Permissions.ClaimType
            && (c.Value == permission || c.Value == Permissions.Wildcard)
        );
}
