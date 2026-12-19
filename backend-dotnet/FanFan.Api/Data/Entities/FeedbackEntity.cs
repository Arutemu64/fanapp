using Microsoft.EntityFrameworkCore;

namespace FanFan.Api.Data;

[Index(nameof(UserId))]
[Index(nameof(CreatedAt), nameof(Id))]
public sealed class FeedbackEntity
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid UserId { get; set; }

    public UserEntity User { get; set; } = null!;

    public required string Text { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
