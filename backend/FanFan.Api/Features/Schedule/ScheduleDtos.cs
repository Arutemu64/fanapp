using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using FanFan.Api.Common;
using FanFan.Api.Data;

namespace FanFan.Api.Features.Schedule;

public sealed record ScheduleResponse(
    Guid? CurrentEventId,
    IReadOnlyList<ScheduleEntryResponse> Entries
);

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(ScheduleBlockStartResponse), "block_start")]
[JsonDerivedType(typeof(ScheduleEventFullResponse), "event")]
public abstract record ScheduleEntryResponse(Guid Id, string Title);

public sealed record ScheduleBlockStartResponse(Guid Id, string Title)
    : ScheduleEntryResponse(Id, Title);

public sealed record ScheduleEventFullResponse(
    Guid Id,
    string Title,
    int? Number,
    int DurationSeconds,
    bool IsSkipped,
    string? NominationTitle,
    int? Position
) : ScheduleEntryResponse(Id, Title);

public sealed record ScheduleSettingsResponse(
    int AnnouncementCooldownSeconds,
    int ChangeoverSeconds
);

public sealed record UpdateScheduleSettingsRequest : IInputModel
{
    [Range(1, int.MaxValue)]
    public PatchField<int> AnnouncementCooldownSeconds { get; init; }

    [Range(0, 600)]
    public PatchField<int> ChangeoverSeconds { get; init; }
}

public sealed record SetCurrentScheduleEventRequest : IInputModel
{
    public required Guid EventId { get; init; }
}

public sealed record UpdateScheduleEventRequest : IInputModel, IValidatableObject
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

public sealed record ScheduleChangeEntryResponse(
    Guid Id,
    ScheduleEntryType Type,
    int? Number,
    string Title
);

public sealed record ScheduleChangeFullResponse(
    Guid Id,
    ScheduleChangeType Type,
    ScheduleChangeOrigin Origin,
    Guid? MailingId,
    bool NextEventChanged,
    ScheduleChangeEntryResponse? ChangedEvent,
    ScheduleChangeEntryResponse? RelatedEntry,
    UserRefResponse? User,
    DateTimeOffset CreatedAt
);

public sealed record ListScheduleChangesResponse(
    IReadOnlyList<ScheduleChangeFullResponse> ScheduleChanges,
    string? NextCursor
);

public sealed record CreateSubscriptionRequest : IInputModel
{
    public required Guid EventId { get; init; }

    [Range(1, 240)]
    public required int LeadMinutes { get; init; }
}

public sealed record CreateSubscriptionResponse(Guid SubscriptionId);

public sealed record SubscriptionEventResponse(Guid Id, int? Number, string Title, int? Position);

public sealed record SubscriptionFullResponse(
    Guid Id,
    int LeadMinutes,
    SubscriptionEventResponse Event
);

public sealed record ListSubscriptionsResponse(
    IReadOnlyList<SubscriptionFullResponse> Subscriptions
);
