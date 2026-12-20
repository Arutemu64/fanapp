using System.ComponentModel.DataAnnotations;
using FanFan.Api.Common;

namespace FanFan.Api.Features.Users;

/// <summary>Ticket summary linked to the current user.</summary>
public sealed record UserTicketResponse(Guid Id, string Barcode, UserRole Role);

/// <summary>Notification delivery preferences for the current user.</summary>
public sealed record UserSettingsResponse(
    bool ReceiveAllAnnouncements,
    bool ReceiveTelegramNotifications,
    bool ReceiveVkNotifications
);

/// <summary>Social identity provider linked to the current user.</summary>
public sealed record UserSocialIdentityResponse(SocialProvider Provider, bool CanUnlink);

/// <summary>Profile, access grants and preferences for the signed-in user.</summary>
public sealed record CurrentUserResponse(
    Guid Id,
    string Username,
    UserRole Role,
    int Number,
    [property: StrictEmailAddress] string? Email,
    string AvatarSeed,
    bool HasPassword,
    bool CanRecoverPassword,
    bool RecentlyAuthenticated,
    UserTicketResponse? Ticket,
    IReadOnlyList<PermissionGrant> Permissions,
    UserSettingsResponse Settings,
    IReadOnlyList<UserSocialIdentityResponse> SocialIdentities
);

/// <summary>Randomly generated available username candidate.</summary>
public sealed record UsernameSuggestionResponse(string Username);

/// <summary>JSON Merge Patch payload for updating the current user's profile.</summary>
public sealed record UpdateCurrentUserRequest : IInputModel
{
    [
        MinLength(3),
        MaxLength(25),
        RegularExpression(@"^[A-Za-zА-Яа-яЁё][A-Za-zА-Яа-яЁё0-9_]{2,24}$")
    ]
    public PatchField<string> Username { get; init; }

    [RegularExpression(@"^[A-Za-z0-9_-]{4,32}$")]
    public PatchField<string> AvatarSeed { get; init; }
}

/// <summary>JSON Merge Patch payload for updating the current user's notification preferences.</summary>
public sealed record UpdateUserSettingsRequest : IInputModel
{
    public PatchField<bool> ReceiveAllAnnouncements { get; init; }

    public PatchField<bool> ReceiveTelegramNotifications { get; init; }

    public PatchField<bool> ReceiveVkNotifications { get; init; }
}
