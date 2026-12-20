using Microsoft.EntityFrameworkCore;

namespace FanFan.Api.Data;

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
