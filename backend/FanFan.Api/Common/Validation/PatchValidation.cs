using System.ComponentModel.DataAnnotations;

namespace FanFan.Api.Common;

// DataAnnotations sees the PATCH wrapper. Only validate values supplied by the caller.
internal sealed class PatchRangeAttribute(int minimum, int maximum)
    : RangeAttribute(minimum, maximum)
{
    public override bool IsValid(object? value) =>
        value is not PatchField<int> { HasValue: true } field || base.IsValid(field.Value);
}

internal sealed class PatchPatternAttribute(string pattern, int minLength, int maxLength)
    : RegularExpressionAttribute(pattern)
{
    public int MinLength => minLength;
    public int MaxLength => maxLength;

    public override bool IsValid(object? value) =>
        value is not PatchField<string> { HasValue: true } field
        || (
            field.Value is { } text
            && text.Length >= MinLength
            && text.Length <= MaxLength
            && base.IsValid(text)
        );
}

[AttributeUsage(AttributeTargets.Property)]
internal sealed class DisableOnlyAttribute : ValidationAttribute
{
    public override bool IsValid(object? value) =>
        value is not PatchField<bool> { HasValue: true, Value: true };
}
