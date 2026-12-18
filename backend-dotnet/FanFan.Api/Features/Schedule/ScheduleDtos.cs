using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using FanFan.Api.Common;
using FanFan.Api.Data;

namespace FanFan.Api.Features.Schedule;

public sealed record ScheduleDto(Guid? CurrentEventId, IReadOnlyList<ScheduleEntryDto> Entries);

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(ScheduleBlockStartDto), "block_start")]
[JsonDerivedType(typeof(ScheduleEventFullDto), "event")]
public abstract record ScheduleEntryDto(Guid Id, string Title);

public sealed record ScheduleBlockStartDto(Guid Id, string Title) : ScheduleEntryDto(Id, Title);

public sealed record ScheduleEventFullDto(
    Guid Id,
    string Title,
    int? Number,
    int DurationSeconds,
    bool IsSkipped,
    string? NominationTitle,
    int? Position
) : ScheduleEntryDto(Id, Title);

public sealed record ScheduleSettingsDto(int AnnouncementCooldownSeconds, int ChangeoverSeconds);

public sealed class UpdateScheduleSettingsInput : IInputModel
{
    [Range(1, int.MaxValue)]
    public PatchField<int> AnnouncementCooldownSeconds { get; init; }

    [Range(0, 600)]
    public PatchField<int> ChangeoverSeconds { get; init; }
}

public sealed class SetCurrentScheduleEventBody : IInputModel
{
    public required Guid EventId { get; init; }
}

public sealed class UpdateScheduleEventBody : IInputModel, IValidatableObject
{
    public PatchField<bool> IsSkipped { get; init; }
    public PatchField<Guid?> PlaceAfterEntryId { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (IsSkipped.HasValue == PlaceAfterEntryId.HasValue)
        {
            yield return new ValidationResult("Exactly one change is required.");
        }
    }
}

public sealed record ScheduleChangeEntryDto(
    Guid Id,
    ScheduleEntryType Type,
    int? Number,
    string Title
);

public sealed record ScheduleChangeFullDto(
    Guid Id,
    ScheduleChangeType Type,
    Guid? MailingId,
    bool NextEventChanged,
    ScheduleChangeEntryDto? ChangedEvent,
    ScheduleChangeEntryDto? RelatedEntry,
    UserRefDto? User,
    DateTimeOffset CreatedAt
);

public sealed record ListScheduleChangesOutput(
    IReadOnlyList<ScheduleChangeFullDto> ScheduleChanges,
    string? NextCursor
);

public sealed class CreateSubscriptionInput : IInputModel
{
    public required Guid EventId { get; init; }

    [Range(1, 240)]
    public required int LeadMinutes { get; init; }
}

public sealed record CreateSubscriptionOutput(Guid SubscriptionId);

public sealed record SubscriptionEventDto(Guid Id, int? Number, string Title, int? Position);

public sealed record SubscriptionFullDto(Guid Id, int LeadMinutes, SubscriptionEventDto Event);

public sealed record ListSubscriptionsOutput(IReadOnlyList<SubscriptionFullDto> Subscriptions);
