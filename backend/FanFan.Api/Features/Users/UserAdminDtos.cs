using FanFan.Api.Common;

namespace FanFan.Api.Features.Users;

/// <summary>Compact user row in the staff user directory.</summary>
public sealed record UserListItemResponse(
    Guid Id,
    string Username,
    UserRole Role,
    [property: StrictEmailAddress] string? Email,
    string AvatarSeed,
    string? TicketBarcode,
    DateTimeOffset CreatedAt
);

/// <summary>Keyset-paginated directory of users.</summary>
public sealed record ListUsersResponse(
    IReadOnlyList<UserListItemResponse> Users,
    int Total,
    string? NextCursor
);

/// <summary>Linked external identity visible to staff.</summary>
public sealed record UserSocialLinkResponse(SocialProvider Provider, string Id);

/// <summary>Staff detail card for a single user account.</summary>
public sealed record UserDetailsResponse(
    Guid Id,
    string Username,
    UserRole Role,
    [property: StrictEmailAddress] string? Email,
    string AvatarSeed,
    string? TicketBarcode,
    DateTimeOffset CreatedAt,
    IReadOnlyList<UserSocialLinkResponse> SocialLinks,
    IReadOnlyList<PermissionGrant> Permissions
);

/// <summary>Request payload for changing another user's role.</summary>
public sealed record SetUserRoleRequest : IInputModel
{
    public required UserRole Role { get; init; }
}
