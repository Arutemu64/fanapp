using System.ComponentModel.DataAnnotations;
using FanFan.Api.Common;

namespace FanFan.Api.Features.Feedback;

public sealed record FeedbackDto(Guid Id, string Text, DateTimeOffset CreatedAt, UserRefDto User);

public sealed record ListFeedbackOutput(IReadOnlyList<FeedbackDto> Feedback, string? NextCursor);

public sealed class SubmitFeedbackInput : IInputModel, IValidatableObject
{
    public Guid FeedbackId { get; init; } = Guid.CreateVersion7();

    [Required, MinLength(1), MaxLength(2000)]
    public required string Text { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (FeedbackId.Version != 7)
        {
            yield return new ValidationResult(
                "feedback_id must be a UUIDv7.",
                [nameof(FeedbackId)]
            );
        }
    }
}

public sealed record SubmitFeedbackOutput(Guid FeedbackId);
