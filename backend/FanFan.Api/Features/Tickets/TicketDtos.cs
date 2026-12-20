using System.ComponentModel.DataAnnotations;
using FanFan.Api.Common;

namespace FanFan.Api.Features.Tickets;

/// <summary>Request payload to link a ticket barcode to the current account.</summary>
public sealed record LinkTicketRequest : IInputModel
{
    [Required, MaxLength(128)]
    public required string Barcode { get; init; }
}

/// <summary>Single ticket row in the organizer ticket directory.</summary>
public sealed record TicketListItemResponse(
    Guid Id,
    string Barcode,
    UserRole Role,
    UserRefResponse? UsedBy,
    bool FromTicketscloud,
    DateTimeOffset? RevokedAt,
    DateTimeOffset CreatedAt
);

/// <summary>Keyset-paginated list of tickets.</summary>
public sealed record ListTicketsResponse(
    IReadOnlyList<TicketListItemResponse> Tickets,
    int Total,
    string? NextCursor
);

/// <summary>Request payload to generate an idempotent batch of tickets.</summary>
public sealed record GenerateTicketsRequest : IInputModel, IValidatableObject
{
    public required Guid BatchId { get; init; }

    public required UserRole Role { get; init; }

    [Range(1, 100)]
    public required int Amount { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (BatchId.Version != 7)
        {
            yield return new ValidationResult("batchId must be a UUIDv7.", [nameof(BatchId)]);
        }
    }
}

/// <summary>Barcodes created by a ticket batch request.</summary>
public sealed record GenerateTicketsResponse(IReadOnlyList<string> Barcodes);

/// <summary>Maps one TicketsCloud event ID to the role granted by its tickets.</summary>
public sealed record TCloudEventRoleResponse : IInputModel
{
    [Required, MaxLength(100)]
    public required string EventId { get; init; }

    public required UserRole Role { get; init; }
}

/// <summary>Current TicketsCloud configuration status and event-to-role mapping.</summary>
public sealed record TCloudEventRolesResponse(
    bool Available,
    IReadOnlyList<TCloudEventRoleResponse> EventRoles
);

/// <summary>Replaces the entire TicketsCloud event-to-role mapping.</summary>
public sealed record SetTCloudEventRolesRequest : IInputModel, IValidatableObject
{
    [Required, MaxLength(100)]
    public required List<TCloudEventRoleResponse> EventRoles { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        for (var i = 0; i < EventRoles.Count; i++)
        {
            var item = EventRoles[i];
            if (item is null)
            {
                yield return new ValidationResult(
                    "eventRoles entry cannot be null.",
                    [nameof(EventRoles)]
                );
                continue;
            }

            if (item.EventId is null || item.EventId.Length > 100)
            {
                yield return new ValidationResult(
                    "eventId exceeds maximum length.",
                    [nameof(EventRoles)]
                );
            }
        }
    }
}

/// <summary>TicketsCloud webhook order reference.</summary>
public sealed record TCloudWebhookOrderRef(string Id);

/// <summary>Inbound TicketsCloud order webhook payload.</summary>
public sealed record TCloudWebhookPayload(TCloudWebhookOrderRef Data);

/// <summary>Summary returned after processing a TicketsCloud webhook.</summary>
public sealed record TCloudWebhookResponse(int NewTicketsCount);
