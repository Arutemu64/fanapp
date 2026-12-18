using Microsoft.EntityFrameworkCore;

namespace FanFan.Api.Data;

[Index(nameof(UserId))]
[Index(nameof(Endpoint), IsUnique = true)]
public sealed class PushSubscriptionEntity
{
    public Guid Id { get; init; } = Guid.CreateVersion7();

    public Guid UserId { get; init; }

    public required string Endpoint { get; init; }

    public required string P256dh { get; init; }

    public required string Auth { get; init; }
}
