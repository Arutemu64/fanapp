using Microsoft.EntityFrameworkCore;

namespace FanFan.Api.Data;

// (UserId, NominationId) uniqueness is a deferrable constraint in the migration so participant swaps can run on sync.
[Index(nameof(ParticipantId))]
[Index(nameof(NominationId))]
[Index(nameof(UserId), nameof(ParticipantId), IsUnique = true)]
public sealed class VoteEntity
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid UserId { get; set; }

    public Guid ParticipantId { get; set; }

    public Guid NominationId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
