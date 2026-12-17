using Microsoft.EntityFrameworkCore;

namespace FanFan.Api.Data;

[Index(nameof(Email), IsUnique = true)]
[Index(nameof(UsernameKey), IsUnique = true)]
[Index(nameof(Number), IsUnique = true)]
public sealed class Account
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public int Number { get; set; }
    public required string Username { get; set; }
    public string UsernameKey { get; private set; } = "";
    public string AvatarSeed { get; set; } = Guid.NewGuid().ToString("N");
    public string Role { get; set; } = "visitor";
    public string[] Permissions { get; set; } = [];
    public string? Email { get; set; }
    public string? PasswordHash { get; set; }
    public bool ReceiveAllAnnouncements { get; set; }
    public bool ReceiveTelegramNotifications { get; set; } = true;
    public bool ReceiveVkNotifications { get; set; }
    public List<SocialIdentity> Identities { get; } = [];
    [System.ComponentModel.DataAnnotations.Timestamp]
    public uint Version { get; set; }
}

[PrimaryKey(nameof(Provider), nameof(Subject))]
[Index(nameof(AccountId), nameof(Provider), IsUnique = true)]
[Index(nameof(Provider), nameof(ProviderId), IsUnique = true)]
public sealed class SocialIdentity
{
    public required string Provider { get; set; }
    public required string Subject { get; set; }
    public long ProviderId { get; set; }
    public Guid AccountId { get; set; }
}

public sealed class LoginSession
{
    public required string Id { get; set; }
    public Guid AccountId { get; set; }
    public Account Account { get; set; } = null!;
    public DateTimeOffset Touched { get; set; }
    public DateTimeOffset Expires { get; set; }
}

public sealed class EmailCode
{
    public required string Id { get; set; }
    public required string Email { get; set; }
    public required string Digest { get; set; }
    public DateTimeOffset Expires { get; set; }
    public int Attempts { get; set; }
}

public sealed class Challenge
{
    public required string Id { get; set; }
    public required string Digest { get; set; }
    public DateTimeOffset Expires { get; set; }
}
