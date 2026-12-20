using Microsoft.EntityFrameworkCore;

namespace FanFan.Api.Data;

[PrimaryKey(nameof(TokenHash))]
[Index(nameof(UserId))]
[Index(nameof(ExpiresAt))]
public sealed class AuthSessionEntity
{
    public static readonly TimeSpan AbsoluteLifetime = TimeSpan.FromDays(90);

    public required string TokenHash { get; set; }

    public Guid UserId { get; set; }

    public UserEntity User { get; set; } = null!;

    public DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? EmailVerifiedAt { get; set; }
}
