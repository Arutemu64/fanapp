using System.ComponentModel.DataAnnotations;
using FanFan.Api.Common;

namespace FanFan.Api.Features.Feedback;

/// <summary>Single feedback submission visible to staff.</summary>
public sealed record FeedbackResponse(
    Guid Id,
    string Text,
    DateTimeOffset CreatedAt,
    UserRefResponse User
);

/// <summary>Keyset-paginated list of feedback submissions.</summary>
public sealed record ListFeedbackResponse(
    IReadOnlyList<FeedbackResponse> Feedback,
    string? NextCursor
);

/// <summary>Payload for submitting free-text feedback about the app.</summary>
public sealed record SubmitFeedbackRequest
{
    public const int TextMinLength = 1;
    public const int TextMaxLength = 2000;

    [UuidV7]
    public Guid FeedbackId { get; init; } = Guid.CreateVersion7();

    [Required(AllowEmptyStrings = true)]
    [RuneLength(TextMaxLength, MinimumLength = TextMinLength)]
    public required string Text { get; init; }
}

public sealed record SubmitFeedbackResponse(Guid FeedbackId);
