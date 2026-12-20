using System.ComponentModel.DataAnnotations;
using FanFan.Api.Common;
using FanFan.Api.Data;

namespace FanFan.Api.Features.Quest;

public sealed record QuestPlayerResponse(
    Guid Id,
    int Number,
    string Username,
    string AvatarSeed,
    int Points
);

public sealed record LeaderboardEntryResponse(int Rank, QuestPlayerResponse Player);

public sealed record GetQuestResponse(
    int Points,
    int? Rank,
    IReadOnlyList<LeaderboardEntryResponse> LeaderboardEntries,
    LeaderboardEntryResponse? OwnEntry
);

public sealed record QuestHistoryItemResponse(
    Guid Id,
    int Amount,
    string Message,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CancelledAt
);

public sealed record ListQuestHistoryResponse(
    IReadOnlyList<QuestHistoryItemResponse> Awards,
    string? NextCursor
);

public sealed record FindQuestPlayersResponse(IReadOnlyList<QuestPlayerResponse> Players);

public sealed record AwardQuestPointsRequest : IInputModel, IValidatableObject
{
    public required Guid AwardId { get; init; }

    [Range(UserEntity.MinGeneratedNumber, UserEntity.MaxGeneratedNumber)]
    public required int UserNumber { get; init; }

    [Range(1, int.MaxValue)]
    public required int Amount { get; init; }

    [Required, MinLength(1), MaxLength(200)]
    public required string Message { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (AwardId.Version != 7)
        {
            yield return new ValidationResult("awardId must be a UUIDv7.", [nameof(AwardId)]);
        }
    }
}

public sealed record AwardQuestPointsResponse(Guid AwardId);

public sealed record QuestAwardItemResponse(
    Guid Id,
    int Amount,
    string Message,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CancelledAt,
    UserRefResponse User,
    UserRefResponse? AwardedBy,
    bool CanCancel
);

public sealed record ListQuestAwardsResponse(
    IReadOnlyList<QuestAwardItemResponse> Awards,
    string? NextCursor
);
