using System.ComponentModel.DataAnnotations;

namespace FanFan.Api.Common;

/// <summary>
/// Validates that a <see cref="Guid"/> value is a version 7 UUID (RFC 9562).
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter)]
public sealed class UuidV7Attribute() : ValidationAttribute("The field must be a UUIDv7.")
{
    public override bool IsValid(object? value) =>
        value is null || (value is Guid id && id.Version == 7);
}
