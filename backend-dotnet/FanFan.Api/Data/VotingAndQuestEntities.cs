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
