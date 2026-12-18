using Microsoft.EntityFrameworkCore;

namespace FanFan.Api.Data;

[Index(nameof(MailingId))]
[Index(nameof(CreatedAt))]
public sealed class NotificationEntity
{
    public Guid Id { get; init; }

    public Guid UserId { get; init; }

    public required string Title { get; init; }

    public required string Body { get; init; }

    public NotificationType Type { get; init; }

    public string? Path { get; init; }

    public Guid? MailingId { get; init; }

    public DateTimeOffset? SeenAt { get; set; }

    public Guid? EventId { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset UpdatedAt { get; set; }
}
