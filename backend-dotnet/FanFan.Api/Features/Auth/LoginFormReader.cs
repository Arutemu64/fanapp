using FanFan.Api.Common;

namespace FanFan.Api.Features.Auth;

internal static class LoginFormReader
{
    private const int MaxPasswordLength = 128;

    internal static async Task<(string Email, string Password)> ReadAsync(
        HttpContext context,
        CancellationToken cancellationToken
    )
    {
        if (!context.Request.HasFormContentType)
        {
            throw new BadHttpRequestException(
                "Expected application/x-www-form-urlencoded.",
                StatusCodes.Status415UnsupportedMediaType
            );
        }

        var form = await context.Request.ReadFormAsync(cancellationToken);
        return ValidateLoginForm(form);
    }

    private static (string Email, string Password) ValidateLoginForm(IFormCollection form)
    {
        var errors = new List<ValidationErrorDetail>();
        foreach (var key in form.Keys)
        {
            if (key is not ("email" or "password"))
            {
                errors.Add(
                    new ValidationErrorDetail(
                        ["body", key],
                        "extra_forbidden",
                        new Dictionary<string, object>(StringComparer.Ordinal)
                    )
                );
            }
        }

        var hasEmail = form.TryGetValue("email", out var emailValues);
        var hasPassword = form.TryGetValue("password", out var passwordValues);
        var rawEmail = hasEmail ? emailValues.ToString() : null;
        var rawPassword = hasPassword ? passwordValues.ToString() : null;

        var normalizedEmail = string.Empty;
        if (!hasEmail || string.IsNullOrEmpty(rawEmail))
        {
            errors.Add(
                new ValidationErrorDetail(
                    ["body", "email"],
                    "missing",
                    new Dictionary<string, object>(StringComparer.Ordinal)
                )
            );
        }
        else if (!EmailNormalizer.TryNormalize(rawEmail, out normalizedEmail))
        {
            errors.Add(
                new ValidationErrorDetail(
                    ["body", "email"],
                    "value_error",
                    new Dictionary<string, object>(StringComparer.Ordinal)
                )
            );
        }

        if (!hasPassword || string.IsNullOrEmpty(rawPassword))
        {
            errors.Add(
                new ValidationErrorDetail(
                    ["body", "password"],
                    "missing",
                    new Dictionary<string, object>(StringComparer.Ordinal)
                )
            );
        }
        else if (rawPassword.Length > MaxPasswordLength)
        {
            errors.Add(
                new ValidationErrorDetail(
                    ["body", "password"],
                    "string_too_long",
                    new Dictionary<string, object>(StringComparer.Ordinal)
                    {
                        ["max_length"] = MaxPasswordLength,
                    }
                )
            );
        }

        if (errors.Count > 0)
        {
            throw new InputValidationException(errors);
        }

        return (normalizedEmail, rawPassword!);
    }
}
