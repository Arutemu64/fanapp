namespace FanFan.Api.Data;

public sealed class MailingEntity
{
    public Guid Id { get; init; }

    public MailingStatus Status { get; set; } = MailingStatus.Pending;

    public Guid? ByUserId { get; init; }

    public UserEntity? ByUser { get; init; }

    public string? Body { get; set; }

    public string? RolesJson { get; set; }

    public int TotalCount { get; set; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset UpdatedAt { get; set; }
}
