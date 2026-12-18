using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;

namespace FanFan.Api.Data;

public enum SyncSource
{
    [JsonStringEnumMemberName("cosplay2")]
    Cosplay2,

    [JsonStringEnumMemberName("tcloud")]
    Tcloud,
}

public enum SyncRunStatus
{
    [JsonStringEnumMemberName("pending")]
    Pending,

    [JsonStringEnumMemberName("running")]
    Running,

    [JsonStringEnumMemberName("finished")]
    Finished,

    [JsonStringEnumMemberName("failed")]
    Failed,
}

[Index(nameof(IssuedByUserId))]
public sealed class TicketBatchEntity
{
    public Guid Id { get; set; }

    public required string Role { get; set; }

    public int Amount { get; set; }

    public Guid? IssuedByUserId { get; set; }

    public List<TicketEntity> Tickets { get; } = [];
}

[Index(nameof(Barcode), IsUnique = true)]
[Index(nameof(IssuedByUserId))]
[Index(nameof(UsedByUserId), IsUnique = true)]
[Index(nameof(TicketscloudTicketId))]
[Index(nameof(TicketscloudOrderId), nameof(TicketscloudTicketId), IsUnique = true)]
[Index(nameof(BatchId))]
[Index(nameof(CreatedAt), nameof(Id))]
public sealed class TicketEntity
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public required string Barcode { get; set; }

    public string Role { get; set; } = "visitor";

    public Guid? IssuedByUserId { get; set; }

    public Guid? UsedByUserId { get; set; }

    public UserEntity? UsedByUser { get; set; }

    public string? TicketscloudTicketId { get; set; }

    public string? TicketscloudOrderId { get; set; }

    public DateTimeOffset? RevokedAt { get; set; }

    public Guid? BatchId { get; set; }

    public TicketBatchEntity? Batch { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

[Index(nameof(ByUserId))]
public sealed class SyncRunEntity
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public SyncSource Source { get; set; }

    public SyncRunStatus Status { get; set; } = SyncRunStatus.Pending;

    public Guid? ByUserId { get; set; }

    public DateTimeOffset? StartedAt { get; set; }

    public DateTimeOffset? FinishedAt { get; set; }

    public string? Result { get; set; }

    public string? Error { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}
