using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using FanFan.Api.Common;

namespace FanFan.Api.Features.Voting;

public enum VotingStatus
{
    [JsonStringEnumMemberName("open")]
    Open,

    [JsonStringEnumMemberName("not_authenticated")]
    NotAuthenticated,

    [JsonStringEnumMemberName("no_ticket")]
    NoTicket,

    [JsonStringEnumMemberName("disabled")]
    Disabled,
}

public sealed record GetVotingStatusOutput(
    bool CanVote,
    VotingStatus Status,
    DateTimeOffset? VotingStartsAt,
    DateTimeOffset? VotingEndsAt
);

public sealed record NominationVoteDto(Guid Id, Guid ParticipantId);

public sealed record NominationVotingDto(
    Guid Id,
    string Code,
    string Title,
    string? WorksUrl,
    int ParticipantsCount,
    NominationVoteDto? UserVote
);

public sealed record ListVotingNominationsOutput(IReadOnlyList<NominationVotingDto> Nominations);

public sealed record ParticipantVoteDto(Guid Id);

public sealed record ParticipantFullDto(
    Guid Id,
    string Title,
    int? VotingNumber,
    int VotesCount,
    ParticipantVoteDto? UserVote
);

public sealed record GetVotingNominationOutput(
    Guid Id,
    string Code,
    string Title,
    string? WorksUrl,
    int ParticipantsCount,
    NominationVoteDto? UserVote,
    IReadOnlyList<ParticipantFullDto> Participants
);

public sealed class AddVoteInput : IInputModel
{
    public required Guid ParticipantId { get; init; }
}

public sealed record AddVoteOutput(Guid VoteId);

public sealed record ContenderDto(Guid ParticipantId, string Title, int VotesCount);

public sealed record VotingDashboardNominationDto(
    Guid Id,
    string Code,
    string Title,
    bool IsVotable,
    int TotalVotes,
    ContenderDto? Leader
);

public sealed record GetVotingDashboardOutput(
    DateTimeOffset? VotingStartsAt,
    DateTimeOffset? VotingEndsAt,
    int ContestPoolSize,
    IReadOnlyList<VotingDashboardNominationDto> Nominations
);

public sealed class SetVotingTimeRangeInput : IInputModel
{
    public required DateTimeOffset? VotingStartsAt { get; init; }

    public required DateTimeOffset? VotingEndsAt { get; init; }
}

public sealed class UpdateNominationBody : IInputModel, IValidatableObject
{
    public PatchField<bool> IsVotable { get; init; }

    // Reject empty patches before hitting access or existence checks, matching Python.
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!IsVotable.HasValue)
        {
            yield return new ValidationResult("Send at least one field to change.");
        }
    }
}

public sealed record UserBaseDto(Guid Id, string Username, UserRole Role);

public sealed record DrawVotingContestWinnerOutput(UserBaseDto? Winner, int PoolSize);
