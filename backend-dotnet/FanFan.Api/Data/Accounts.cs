using System.Security.Cryptography;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;

namespace FanFan.Api.Data;

[Index(nameof(Email), IsUnique = true)]
[Index(nameof(Number), IsUnique = true)]
[Index(nameof(Role))]
[Index(nameof(CreatedAt), nameof(Id))]
public sealed class UserEntity
{
    public static readonly Guid SystemUserId = Guid.Empty;
    public static readonly Guid StageConsoleUserId = new("00000000-0000-0000-0000-000000000001");
    public static readonly Guid StageConsolePermissionId = new("00000000-0000-0000-0000-000000000002");

    public const int MinGeneratedNumber = 100_000;
    public const int MaxGeneratedNumber = 999_999;

    public Guid Id { get; set; } = Guid.CreateVersion7();

    public required string Username { get; set; }

    public string? HashedPassword { get; set; }

    public string? Email { get; set; }

    public string AvatarSeed { get; set; } = GenerateAvatarSeed();

    public int Number { get; set; } = GenerateUserNumber();

    public bool ReceiveAllAnnouncements { get; set; }

    public bool ReceiveTelegramNotifications { get; set; } = true;

    public bool ReceiveVkNotifications { get; set; }

    public string Role { get; set; } = "visitor";

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public List<SocialIdentityEntity> SocialIdentities { get; } = [];

    public List<UserPermissionEntity> Permissions { get; } = [];

    public TicketEntity? Ticket { get; set; }

    public static string GenerateAvatarSeed() =>
        WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(9));

    public static int GenerateUserNumber() =>
        RandomNumberGenerator.GetInt32(MinGeneratedNumber, MaxGeneratedNumber + 1);
}

[Index(nameof(Provider), nameof(Subject), IsUnique = true)]
[Index(nameof(UserId), nameof(Provider), IsUnique = true)]
public sealed class SocialIdentityEntity
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid UserId { get; set; }

    public UserEntity User { get; set; } = null!;

    public required string Provider { get; set; }

    public required string Subject { get; set; }

    public long ProviderUserId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

[Index(nameof(Permission))]
[Index(nameof(UserId), nameof(Permission), IsUnique = true)]
public sealed class UserPermissionEntity
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid UserId { get; set; }

    public UserEntity User { get; set; } = null!;

    public required string Permission { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

[PrimaryKey(nameof(TokenHash))]
[Index(nameof(UserId))]
[Index(nameof(ExpiresAt))]
public sealed class AuthSessionEntity
{
    public required string TokenHash { get; set; }

    public Guid UserId { get; set; }

    public UserEntity User { get; set; } = null!;

    public DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

[PrimaryKey(nameof(Purpose), nameof(Subject))]
[Index(nameof(ExpiresAt))]
public sealed class AuthCodeEntity
{
    public required string Purpose { get; set; }

    public required string Subject { get; set; }

    public required string CodeHash { get; set; }

    public required string Value { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

[PrimaryKey(nameof(Key))]
[Index(nameof(ExpiresAt))]
public sealed class RateLimitEntity
{
    public required string Key { get; set; }

    public int Hits { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

[PrimaryKey(nameof(Key))]
[Index(nameof(ExpiresAt))]
public sealed class CooldownEntity
{
    public required string Key { get; set; }

    public required string Token { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class DataProtectionKeyEntity
{
    public int Id { get; set; }

    public string? FriendlyName { get; set; }

    public required string Xml { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
