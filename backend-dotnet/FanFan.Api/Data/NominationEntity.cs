using Microsoft.EntityFrameworkCore;

namespace FanFan.Api.Data;

[Index(nameof(Cosplay2Id), IsUnique = true)]
public sealed class NominationEntity
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public int Cosplay2Id { get; set; }

    public required string Code { get; set; }

    public required string Title { get; set; }

    public bool IsVotable { get; set; }

    public string? WorksUrl { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public List<ParticipantEntity> Participants { get; } = [];
}
