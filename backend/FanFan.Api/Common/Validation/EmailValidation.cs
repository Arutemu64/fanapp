using System.ComponentModel.DataAnnotations;
using System.Net.Mail;

namespace FanFan.Api.Common;

/// <summary>
/// Validates and normalizes client-supplied email addresses at the HTTP boundary (HTTP 400 on invalid format).
/// </summary>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Parameter)]
public sealed class StrictEmailAddressAttribute() : DataTypeAttribute(DataType.EmailAddress)
{
    public override bool IsValid(object? value)
    {
        if (value is null)
        {
            return true;
        }

        return value is string raw && EmailNormalizer.TryNormalize(raw, out _);
    }
}

public static class EmailNormalizer
{
    public const int MaxEmailLength = 254;

    public static bool TryNormalize(string? raw, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var candidate = raw.Trim().ToLowerInvariant();
        if (
            candidate.Length > MaxEmailLength
            || candidate.Any(char.IsWhiteSpace)
            || !MailAddress.TryCreate(candidate, out var parsed)
            || !string.Equals(parsed.Address, candidate, StringComparison.OrdinalIgnoreCase)
        )
        {
            return false;
        }

        var host = parsed.Host;
        var dotIndex = host.LastIndexOf('.');
        if (
            dotIndex <= 0
            || dotIndex >= host.Length - 2
            || host.StartsWith('.')
            || host.Contains("..", StringComparison.Ordinal)
        )
        {
            return false;
        }

        normalized = candidate;
        return true;
    }

    public static string NormalizeOrThrowDomain(string? raw) =>
        TryNormalize(raw, out var normalized)
            ? normalized
            : throw new ConstraintViolationException(ErrorCodes.InvalidEmail);
}
