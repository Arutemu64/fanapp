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

public sealed record GetVotingStatusResponse(
    bool CanVote,
    VotingStatus Status,
    DateTimeOffset? VotingStartsAt,
    DateTimeOffset? VotingEndsAt
);

public sealed record NominationVoteResponse(Guid Id, Guid ParticipantId);

public sealed record NominationVotingResponse(
    Guid Id,
    string Code,
    string Title,
    string? WorksUrl,
    int ParticipantsCount,
    NominationVoteResponse? UserVote
);

public sealed record ListVotingNominationsResponse(
    IReadOnlyList<NominationVotingResponse> Nominations
);

public sealed record ParticipantVoteResponse(Guid Id);

public sealed record ParticipantFullResponse(
    Guid Id,
    string Title,
    int? VotingNumber,
    int VotesCount,
    ParticipantVoteResponse? UserVote
);

public sealed record GetVotingNominationResponse(
    Guid Id,
    string Code,
    string Title,
    string? WorksUrl,
    int ParticipantsCount,
    NominationVoteResponse? UserVote,
    IReadOnlyList<ParticipantFullResponse> Participants
);

public sealed record AddVoteRequest : IInputModel
{
    public required Guid ParticipantId { get; init; }
}

public sealed record AddVoteResponse(Guid VoteId);

public sealed record ContenderResponse(Guid ParticipantId, string Title, int VotesCount);

public sealed record VotingDashboardNominationResponse(
    Guid Id,
    string Code,
    string Title,
    bool IsVotable,
    int TotalVotes,
    ContenderResponse? Leader
);

public sealed record GetVotingDashboardResponse(
    DateTimeOffset? VotingStartsAt,
    DateTimeOffset? VotingEndsAt,
    int ContestPoolSize,
    IReadOnlyList<VotingDashboardNominationResponse> Nominations
);

public sealed record SetVotingTimeRangeRequest : IInputModel
{
    public required DateTimeOffset? VotingStartsAt { get; init; }

    public required DateTimeOffset? VotingEndsAt { get; init; }
}

public sealed record UpdateNominationRequest : IInputModel, IValidatableObject
{
    public PatchField<bool> IsVotable { get; init; }

    // Reject empty patches before hitting access or existence checks, so malformed requests fail consistently.
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!IsVotable.HasValue)
        {
            yield return new ValidationResult("Send at least one field to change.");
        }
    }
}

public sealed record UserBaseResponse(Guid Id, string Username, UserRole Role);

public sealed record DrawVotingContestWinnerResponse(UserBaseResponse? Winner, int PoolSize);
