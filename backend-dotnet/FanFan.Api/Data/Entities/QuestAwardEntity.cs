using Microsoft.EntityFrameworkCore;

namespace FanFan.Api.Data;

[Index(nameof(AwardedBy))]
[Index(nameof(UserId), nameof(CreatedAt), IsDescending = [false, true])]
public sealed class QuestAwardEntity
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid UserId { get; set; }

    public UserEntity? User { get; set; }

    public int Amount { get; set; }

    public required string Message { get; set; }

    public Guid? AwardedBy { get; set; }

    public UserEntity? Awarder { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? CancelledAt { get; set; }

    public Guid? CancelledBy { get; set; }
}
