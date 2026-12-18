using Microsoft.EntityFrameworkCore;

namespace FanFan.Api.Data;

[PrimaryKey(nameof(Key))]
[Index(nameof(ExpiresAt))]
public sealed class RateLimitEntity
{
    public required string Key { get; set; }

    public int Hits { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
