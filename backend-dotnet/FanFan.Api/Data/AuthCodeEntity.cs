using Microsoft.EntityFrameworkCore;

namespace FanFan.Api.Data;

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
