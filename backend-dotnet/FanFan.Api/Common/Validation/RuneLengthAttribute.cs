using System.ComponentModel.DataAnnotations;

namespace FanFan.Api.Common;

/// <summary>
/// Validates string length by Unicode scalar values (runes) instead of UTF-16 code units.
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter)]
public sealed class RuneLengthAttribute(int maximumLength) : ValidationAttribute
{
    public int MinimumLength { get; set; }

    public int MaximumLength { get; } = maximumLength;

    public override bool IsValid(object? value)
    {
        if (value is null)
        {
            return true;
        }

        if (value is not string text)
        {
            return false;
        }

        var count = text.EnumerateRunes().Count();
        return count >= MinimumLength && count <= MaximumLength;
    }
}
