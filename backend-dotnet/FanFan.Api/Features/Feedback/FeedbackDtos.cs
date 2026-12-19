using System.ComponentModel.DataAnnotations;
using FanFan.Api.Common;

namespace FanFan.Api.Features.Feedback;

public sealed record FeedbackDto(Guid Id, string Text, DateTimeOffset CreatedAt, UserRefDto User);

public sealed record ListFeedbackOutput(IReadOnlyList<FeedbackDto> Feedback, string? NextCursor);

public sealed class SubmitFeedbackInput : IInputModel, IValidatableObject
{
    public const int TextMinLength = 1;
    public const int TextMaxLength = 2000;

    public Guid FeedbackId { get; init; } = Guid.CreateVersion7();

    [Required(AllowEmptyStrings = true)]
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

        // Count Unicode scalar values instead of UTF-16 code units, matching the API contract.
        var runeCount = Text.EnumerateRunes().Count();
        if (runeCount is < TextMinLength or > TextMaxLength)
        {
            yield return new ValidationResult(
                $"text must be between {TextMinLength} and {TextMaxLength} characters.",
                [nameof(Text)]
            );
        }
    }
}

public sealed record SubmitFeedbackOutput(Guid FeedbackId);
