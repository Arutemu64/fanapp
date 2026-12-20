using System.ComponentModel.DataAnnotations;
using FanFan.Api.Common;

namespace FanFan.Api.Features.Feedback;

public sealed record FeedbackResponse(
    Guid Id,
    string Text,
    DateTimeOffset CreatedAt,
    UserRefResponse User
);

public sealed record ListFeedbackResponse(
    IReadOnlyList<FeedbackResponse> Feedback,
    string? NextCursor
);

public sealed record SubmitFeedbackRequest : IInputModel, IValidatableObject
{
    public const int TextMinLength = 1;
    public const int TextMaxLength = 2000;

    public Guid FeedbackId { get; init; } = Guid.CreateVersion7();

    [Required(AllowEmptyStrings = true)]
    [RuneLength(TextMaxLength, MinimumLength = TextMinLength)]
    public required string Text { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (FeedbackId.Version != 7)
        {
            yield return new ValidationResult("feedbackId must be a UUIDv7.", [nameof(FeedbackId)]);
        }
    }
}

public sealed record SubmitFeedbackResponse(Guid FeedbackId);
