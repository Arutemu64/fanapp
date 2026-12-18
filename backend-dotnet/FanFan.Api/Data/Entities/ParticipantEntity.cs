using Microsoft.EntityFrameworkCore;

namespace FanFan.Api.Data;

[Index(nameof(Cosplay2Id), IsUnique = true)]
[Index(nameof(Id), nameof(NominationId), IsUnique = true)]
public sealed class ParticipantEntity
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public int Cosplay2Id { get; set; }

    public required string Title { get; set; }

    public int? VotingNumber { get; set; }

    public Guid NominationId { get; set; }

    public NominationEntity? Nomination { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}
