using FanFan.Api.Common;
using FanFan.Api.Features.Auth;

namespace FanFan.Api.Features.Users;

/// <summary>Compact user row in the staff user directory.</summary>
public sealed record UserListItemDto(
    Guid Id,
    string Username,
    UserRole Role,
    [property: StrictEmailAddress] string? Email,
    string AvatarSeed,
    string? TicketBarcode,
    DateTimeOffset CreatedAt
);

/// <summary>Keyset-paginated directory of users.</summary>
public sealed record ListUsersOutput(
    IReadOnlyList<UserListItemDto> Users,
    int Total,
    string? NextCursor
);

/// <summary>Linked external identity visible to staff.</summary>
public sealed record UserSocialLinkDto(SocialProvider Provider, string Id);

/// <summary>Staff detail card for a single user account.</summary>
public sealed record UserDetailsDto(
    Guid Id,
    string Username,
    UserRole Role,
    [property: StrictEmailAddress] string? Email,
    string AvatarSeed,
    string? TicketBarcode,
    DateTimeOffset CreatedAt,
    IReadOnlyList<UserSocialLinkDto> SocialLinks,
    IReadOnlyList<PermissionGrant> Permissions
);

/// <summary>Request payload for changing another user's role.</summary>
public sealed class SetUserRoleBody : IInputModel
{
    public required UserRole Role { get; init; }
}
