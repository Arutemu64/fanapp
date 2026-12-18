using System.ComponentModel.DataAnnotations;
using FanFan.Api.Common;
using FanFan.Api.Data;

namespace FanFan.Api.Features.Quest;

public sealed record QuestPlayerDto(
    Guid Id,
    int Number,
    string Username,
    string AvatarSeed,
    int Points);

public sealed record LeaderboardEntryDto(
    int Rank,
    QuestPlayerDto Player);

public sealed record GetQuestOutput(
    int Points,
    int? Rank,
    IReadOnlyList<LeaderboardEntryDto> LeaderboardEntries,
    LeaderboardEntryDto? OwnEntry);

public sealed record QuestHistoryItemDto(
    Guid Id,
    int Amount,
    string Message,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CancelledAt);

public sealed record ListQuestHistoryOutput(
    IReadOnlyList<QuestHistoryItemDto> Awards,
    string? NextCursor);

public sealed record FindQuestPlayersOutput(IReadOnlyList<QuestPlayerDto> Players);

public sealed class AwardQuestPointsInput : IInputModel, IValidatableObject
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
            yield return new ValidationResult("award_id must be a UUIDv7.", [nameof(AwardId)]);
        }
    }
}

public sealed record AwardQuestPointsOutput(Guid AwardId);

public sealed record QuestAwardItemDto(
    Guid Id,
    int Amount,
    string Message,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CancelledAt,
    UserRefDto User,
    UserRefDto? AwardedBy,
    bool CanCancel);

public sealed record ListQuestAwardsOutput(
    IReadOnlyList<QuestAwardItemDto> Awards,
    string? NextCursor);
