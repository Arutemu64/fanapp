using System.ComponentModel.DataAnnotations;
using System.Reflection;
using System.Text.Json;

namespace FanFan.Api.Common;

/// <summary>
/// Parses and validates client JSON bodies, translating structural and attribute violations into
/// RFC 9457 ValidationProblem (HTTP 400) responses compatible with frontend/src/lib/api/errors.ts.
/// </summary>
public static class InputModelBinder
{
    private static readonly NullabilityInfoContext Nullability = new();

    public static async Task<T> BindAndValidateAsync<T>(
        HttpContext context,
        CancellationToken cancellationToken
    )
        where T : class, IInputModel
    {
        if (!context.Request.HasJsonContentType())
        {
            throw new BadHttpRequestException(
                "Expected JSON.",
                StatusCodes.Status415UnsupportedMediaType
            );
        }

        T? model;
        try
        {
            model = await context.Request.ReadFromJsonAsync<T>(
                FanFanJson.StrictInputOptions,
                cancellationToken
            );
        }
        catch (JsonException ex)
        {
            var field = ex.Path?.TrimStart('$', '.') ?? string.Empty;
            throw new InputValidationException([
                new ValidationErrorDetail(
                    ["body", field],
                    "invalid",
                    new Dictionary<string, object>(StringComparer.Ordinal)
                ),
            ]);
        }

        if (model is null)
        {
            throw new InputValidationException([
                new ValidationErrorDetail(
                    ["body"],
                    "required",
                    new Dictionary<string, object>(StringComparer.Ordinal)
                ),
            ]);
        }

        var errors = ValidateAttributes(model, context.RequestServices);
        if (errors.Count != 0)
        {
            throw new InputValidationException(errors);
        }

        return model;
    }

    public static IReadOnlyList<ValidationErrorDetail> ValidateAttributes<T>(
        T model,
        IServiceProvider? services = null
    )
        where T : class
    {
        var errors = new List<ValidationErrorDetail>();
        var properties = typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance);

        foreach (var prop in properties)
        {
            var rawValue = prop.GetValue(model);
            if (rawValue is IOptionalValue optional)
            {
                if (!optional.HasValue)
                {
                    continue;
                }

                rawValue = optional.BoxedValue;
                if (
                    rawValue is null
                    && Nullability.Create(prop).GenericTypeArguments[0].ReadState
                        == NullabilityState.NotNull
                )
                {
                    errors.Add(
                        new ValidationErrorDetail(
                            ["body", FanFanJson.PropertyName(prop.Name)],
                            "required",
                            new Dictionary<string, object>(StringComparer.Ordinal)
                        )
                    );
                    continue;
                }
            }

            ValidatePropertyAttributes(model, prop, rawValue, services, errors);
        }

        if (model is IValidatableObject validatable)
        {
            var context = new ValidationContext(model, services, items: null);
            foreach (var result in validatable.Validate(context))
            {
                var field = result.MemberNames.FirstOrDefault();
                IReadOnlyList<object> loc = string.IsNullOrEmpty(field)
                    ? ["body"]
                    : ["body", FanFanJson.PropertyName(field)];
                errors.Add(
                    new ValidationErrorDetail(
                        loc,
                        "invalid",
                        new Dictionary<string, object>(StringComparer.Ordinal)
                    )
                );
            }
        }

        return errors;
    }

    private static void ValidatePropertyAttributes(
        object instance,
        PropertyInfo prop,
        object? value,
        IServiceProvider? services,
        List<ValidationErrorDetail> errors
    )
    {
        var jsonName = FanFanJson.PropertyName(prop.Name);
        var attributes = prop.GetCustomAttributes<ValidationAttribute>(inherit: true);
        var context = new ValidationContext(instance, services, items: null)
        {
            MemberName = prop.Name,
        };

        foreach (var attribute in attributes)
        {
            if (attribute.GetValidationResult(value, context) == ValidationResult.Success)
            {
                continue;
            }

            var (errorType, ctx) = ClassifyValidationAttribute(attribute, value);
            errors.Add(new ValidationErrorDetail(["body", jsonName], errorType, ctx));
        }
    }

    private static (
        string Type,
        IReadOnlyDictionary<string, object> Ctx
    ) ClassifyValidationAttribute(ValidationAttribute attribute, object? value)
    {
        return attribute switch
        {
            RequiredAttribute => (
                "required",
                new Dictionary<string, object>(StringComparer.Ordinal)
            ),
            MinLengthAttribute min => (
                "tooShort",
                new Dictionary<string, object>(StringComparer.Ordinal)
                {
                    ["minLength"] = min.Length,
                }
            ),
            MaxLengthAttribute max => (
                "tooLong",
                new Dictionary<string, object>(StringComparer.Ordinal)
                {
                    ["maxLength"] = max.Length,
                }
            ),
            StringLengthAttribute strLen => ClassifyStringLength(strLen, value as string),
            RuneLengthAttribute runeLen => ClassifyRuneLength(runeLen, value as string),
            RangeAttribute range => ClassifyRange(range, value),
            RegularExpressionAttribute => (
                "pattern",
                new Dictionary<string, object>(StringComparer.Ordinal)
            ),
            EmailAddressAttribute => (
                "invalid",
                new Dictionary<string, object>(StringComparer.Ordinal)
            ),
            _ => ("invalid", new Dictionary<string, object>(StringComparer.Ordinal)),
        };
    }

    private static (string Type, IReadOnlyDictionary<string, object> Ctx) ClassifyStringLength(
        StringLengthAttribute attr,
        string? value
    )
    {
        if (value is not null && attr.MinimumLength > 0 && value.Length < attr.MinimumLength)
        {
            return (
                "tooShort",
                new Dictionary<string, object>(StringComparer.Ordinal)
                {
                    ["minLength"] = attr.MinimumLength,
                }
            );
        }

        return (
            "tooLong",
            new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["maxLength"] = attr.MaximumLength,
            }
        );
    }

    private static (string Type, IReadOnlyDictionary<string, object> Ctx) ClassifyRuneLength(
        RuneLengthAttribute attr,
        string? value
    )
    {
        if (
            value is not null
            && attr.MinimumLength > 0
            && value.EnumerateRunes().Count() < attr.MinimumLength
        )
        {
            return (
                "tooShort",
                new Dictionary<string, object>(StringComparer.Ordinal)
                {
                    ["minLength"] = attr.MinimumLength,
                }
            );
        }

        return (
            "tooLong",
            new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["maxLength"] = attr.MaximumLength,
            }
        );
    }

    private static (string Type, IReadOnlyDictionary<string, object> Ctx) ClassifyRange(
        RangeAttribute range,
        object? value
    )
    {
        if (
            value is IConvertible convertible
            && range.Minimum is IConvertible minConv
            && range.Maximum is IConvertible maxConv
        )
        {
            var actual = convertible.ToDouble(System.Globalization.CultureInfo.InvariantCulture);
            var min = minConv.ToDouble(System.Globalization.CultureInfo.InvariantCulture);
            if (actual < min)
            {
                return (
                    "minimum",
                    new Dictionary<string, object>(StringComparer.Ordinal)
                    {
                        ["ge"] = range.Minimum,
                    }
                );
            }

            return (
                "maximum",
                new Dictionary<string, object>(StringComparer.Ordinal) { ["le"] = range.Maximum }
            );
        }

        return ("invalid", new Dictionary<string, object>(StringComparer.Ordinal));
    }
}
