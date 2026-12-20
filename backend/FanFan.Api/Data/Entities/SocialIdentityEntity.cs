using Microsoft.EntityFrameworkCore;

namespace FanFan.Api.Data;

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
