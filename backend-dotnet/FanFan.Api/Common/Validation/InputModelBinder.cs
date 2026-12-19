using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace FanFan.Api.Common;

/// <summary>
/// Parses and validates client JSON bodies, translating structural and attribute violations into
/// RFC 9457 ValidationProblem (HTTP 422) responses compatible with frontend/src/lib/api/errors.ts.
/// </summary>
public static partial class InputModelBinder
{
    private static readonly NullabilityInfoContext Nullability = new();

    [GeneratedRegex(
        @"The JSON property '(?<property>[^']+)' could not be mapped",
        RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex UnmappedPropertyRegex();

    [GeneratedRegex(
        @"missing required properties[^:]*:\s*(?<properties>.+)$",
        RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex MissingPropertiesRegex();

    public static async Task<T> BindAndValidateAsync<T>(
        HttpContext httpContext,
        CancellationToken cancellationToken = default
    )
        where T : class, IInputModel
    {
        JsonDocument document;
        try
        {
            document = await JsonDocument.ParseAsync(
                httpContext.Request.Body,
                new JsonDocumentOptions { AllowTrailingCommas = false },
                cancellationToken
            );
        }
        catch (JsonException)
        {
            throw new InputValidationException([
                new ValidationErrorDetail(
                    ["body"],
                    "json_invalid",
                    new Dictionary<string, object>(StringComparer.Ordinal)
                ),
            ]);
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                throw new InputValidationException([
                    new ValidationErrorDetail(
                        ["body"],
                        "model_type",
                        new Dictionary<string, object>(StringComparer.Ordinal)
                    ),
                ]);
            }

            RejectExplicitNullOnNonNullableOptionals<T>(document.RootElement);

            T model;
            try
            {
                model = document.RootElement.Deserialize<T>(FanFanJson.StrictInputOptions)
                    ?? throw new InputValidationException([
                        new ValidationErrorDetail(
                            ["body"],
                            "model_type",
                            new Dictionary<string, object>(StringComparer.Ordinal)
                        ),
                    ]);
            }
            catch (JsonException ex)
            {
                throw new InputValidationException(TranslateJsonException<T>(ex));
            }

            var attributeErrors = ValidateAttributes(model, httpContext.RequestServices);
            if (attributeErrors.Count > 0)
            {
                throw new InputValidationException(attributeErrors);
            }

            return model;
        }
    }

    private static void RejectExplicitNullOnNonNullableOptionals<T>(JsonElement root)
    {
        var errors = new List<ValidationErrorDetail>();
        foreach (var prop in typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            var snakeName = FanFanJson.ToSnakeCase(prop.Name);
            if (
                !root.TryGetProperty(snakeName, out var element)
                || element.ValueKind != JsonValueKind.Null
            )
            {
                continue;
            }

            if (IsOptional(prop.PropertyType))
            {
                var info = Nullability.Create(prop);
                var innerNullable =
                    info.GenericTypeArguments.Length == 1
                    && info.GenericTypeArguments[0].ReadState == NullabilityState.Nullable;
                if (!innerNullable)
                {
                    errors.Add(
                        new ValidationErrorDetail(
                            ["body", snakeName],
                            "value_error",
                            new Dictionary<string, object>(StringComparer.Ordinal)
                        )
                    );
                }
            }
            else
            {
                var info = Nullability.Create(prop);
                if (info.WriteState != NullabilityState.Nullable)
                {
                    errors.Add(
                        new ValidationErrorDetail(
                            ["body", snakeName],
                            "value_error",
                            new Dictionary<string, object>(StringComparer.Ordinal)
                        )
                    );
                }
            }
        }

        if (errors.Count > 0)
        {
            throw new InputValidationException(errors);
        }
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
                    : ["body", FanFanJson.ToSnakeCase(field)];
                errors.Add(
                    new ValidationErrorDetail(
                        loc,
                        "value_error",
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
        var snakeName = FanFanJson.ToSnakeCase(prop.Name);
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
            errors.Add(new ValidationErrorDetail(["body", snakeName], errorType, ctx));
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
                "missing",
                new Dictionary<string, object>(StringComparer.Ordinal)
            ),
            MinLengthAttribute min => (
                "string_too_short",
                new Dictionary<string, object>(StringComparer.Ordinal)
                {
                    ["min_length"] = min.Length,
                }
            ),
            MaxLengthAttribute max => (
                "string_too_long",
                new Dictionary<string, object>(StringComparer.Ordinal)
                {
                    ["max_length"] = max.Length,
                }
            ),
            StringLengthAttribute strLen => ClassifyStringLength(strLen, value as string),
            RuneLengthAttribute runeLen => ClassifyRuneLength(runeLen, value as string),
            RangeAttribute range => ClassifyRange(range, value),
            RegularExpressionAttribute => (
                "string_pattern_mismatch",
                new Dictionary<string, object>(StringComparer.Ordinal)
            ),
            EmailAddressAttribute => (
                "value_error",
                new Dictionary<string, object>(StringComparer.Ordinal)
            ),
            _ => ("value_error", new Dictionary<string, object>(StringComparer.Ordinal)),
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
                "string_too_short",
                new Dictionary<string, object>(StringComparer.Ordinal)
                {
                    ["min_length"] = attr.MinimumLength,
                }
            );
        }

        return (
            "string_too_long",
            new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["max_length"] = attr.MaximumLength,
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
                "string_too_short",
                new Dictionary<string, object>(StringComparer.Ordinal)
                {
                    ["min_length"] = attr.MinimumLength,
                }
            );
        }

        return (
            "string_too_long",
            new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["max_length"] = attr.MaximumLength,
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
                    "greater_than_equal",
                    new Dictionary<string, object>(StringComparer.Ordinal)
                    {
                        ["ge"] = range.Minimum,
                    }
                );
            }

            return (
                "less_than_equal",
                new Dictionary<string, object>(StringComparer.Ordinal) { ["le"] = range.Maximum }
            );
        }

        return ("value_error", new Dictionary<string, object>(StringComparer.Ordinal));
    }

    private static ValidationErrorDetail[] TranslateJsonException<T>(JsonException ex)
    {
        var unmappedMatch = UnmappedPropertyRegex().Match(ex.Message);
        if (unmappedMatch.Success)
        {
            return
            [
                new ValidationErrorDetail(
                    ["body", unmappedMatch.Groups["property"].Value],
                    "extra_forbidden",
                    new Dictionary<string, object>(StringComparer.Ordinal)
                ),
            ];
        }

        var missingMatch = MissingPropertiesRegex().Match(ex.Message);
        if (missingMatch.Success)
        {
            var fields = missingMatch
                .Groups["properties"]
                .Value.Split(
                    ',',
                    StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
                )
                .Select(f => f.Trim(' ', '.', '\'', '"'))
                .Where(f => f.Length > 0)
                .ToArray();
            if (fields.Length > 0)
            {
                return fields
                    .Select(f => new ValidationErrorDetail(
                        ["body", f],
                        "missing",
                        new Dictionary<string, object>(StringComparer.Ordinal)
                    ))
                    .ToArray();
            }
        }

        var pathSegments = ParseJsonPath(ex.Path);
        var errorType = ResolveJsonErrorType<T>(ex, pathSegments);
        return
        [
            new ValidationErrorDetail(
                pathSegments,
                errorType,
                new Dictionary<string, object>(StringComparer.Ordinal)
            ),
        ];
    }

    private static List<object> ParseJsonPath(string? jsonPath)
    {
        var loc = new List<object> { "body" };
        if (string.IsNullOrWhiteSpace(jsonPath) || jsonPath == "$")
        {
            return loc;
        }

        var trimmed = jsonPath.StartsWith("$.", StringComparison.Ordinal)
            ? jsonPath[2..]
            : jsonPath.TrimStart('$', '.');

        foreach (var part in trimmed.Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            var bracketIdx = part.IndexOf('[');
            if (bracketIdx < 0)
            {
                loc.Add(part);
                continue;
            }

            if (bracketIdx > 0)
            {
                loc.Add(part[..bracketIdx]);
            }

            var indexText = part[(bracketIdx + 1)..].TrimEnd(']');
            if (
                int.TryParse(
                    indexText,
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out var idx
                )
            )
            {
                loc.Add(idx);
            }
        }

        return loc;
    }

    private static string ResolveJsonErrorType<T>(JsonException ex, List<object> loc)
    {
        if (ex is FieldParseJsonException typed)
        {
            return typed.ErrorType;
        }

        if (ex.InnerException is FieldParseJsonException innerTyped)
        {
            return innerTyped.ErrorType;
        }

        if (loc.Count >= 2 && loc[1] is string fieldName)
        {
            var prop = typeof(T)
                .GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .FirstOrDefault(p => FanFanJson.ToSnakeCase(p.Name) == fieldName);
            if (prop is not null)
            {
                var targetType = UnwrapPropertyType(prop.PropertyType);
                if (
                    targetType == typeof(int)
                    || targetType == typeof(long)
                    || targetType == typeof(short)
                )
                {
                    return "int_parsing";
                }

                if (
                    targetType == typeof(double)
                    || targetType == typeof(float)
                    || targetType == typeof(decimal)
                )
                {
                    return "float_parsing";
                }
            }
        }

        return "value_error";
    }

    private static bool IsOptional(Type type) =>
        type.IsGenericType && type.GetGenericTypeDefinition() == typeof(PatchField<>);

    private static Type UnwrapPropertyType(Type type)
    {
        if (IsOptional(type))
        {
            type = type.GetGenericArguments()[0];
        }

        return Nullable.GetUnderlyingType(type) ?? type;
    }
}
