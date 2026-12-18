using Microsoft.EntityFrameworkCore;

namespace FanFan.Api.Data;

[PrimaryKey(nameof(Key))]
[Index(nameof(ExpiresAt))]
public sealed class CooldownEntity
{
    public required string Key { get; set; }

    public required string Token { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
