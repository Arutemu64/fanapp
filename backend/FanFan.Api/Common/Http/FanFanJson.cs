using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace FanFan.Api.Common;

/// <summary>
/// Marker interface for client-supplied request DTOs that forbid unknown JSON fields.
/// </summary>
public interface IInputModel;

public static class FanFanJson
{
    public static readonly JsonSerializerOptions DefaultOptions = CreateOptions(
        disallowUnmapped: false
    );

    public static readonly JsonSerializerOptions StrictInputOptions = CreateOptions(
        disallowUnmapped: true
    );

    public static void Configure(JsonSerializerOptions options, bool disallowUnmapped = false)
    {
        options.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
        options.RespectNullableAnnotations = disallowUnmapped;
        options.DictionaryKeyPolicy = null;
        options.DefaultIgnoreCondition = JsonIgnoreCondition.Never;
        options.UnmappedMemberHandling = disallowUnmapped
            ? JsonUnmappedMemberHandling.Disallow
            : JsonUnmappedMemberHandling.Skip;

        options.Converters.Clear();
        options.Converters.Add(new AwareDateTimeOffsetJsonConverter());
        options.Converters.Add(new OptionalJsonConverterFactory());
        options.Converters.Add(
            new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower, allowIntegerValues: false)
        );
    }

    private static JsonSerializerOptions CreateOptions(bool disallowUnmapped)
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        Configure(options, disallowUnmapped);
        return options;
    }

    public static string PropertyName(string name) => JsonNamingPolicy.CamelCase.ConvertName(name);
}

/// <summary>
/// Enforces explicit timezone offsets on incoming ISO-8601 strings and emits 'Z' for UTC instants.
/// </summary>
public sealed partial class AwareDateTimeOffsetJsonConverter : JsonConverter<DateTimeOffset>
{
    [GeneratedRegex(
        @"(?:[Zz]|[+\-]\d{2}:?\d{2})$",
        RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex ExplicitOffsetPattern();

    public override DateTimeOffset Read(
        ref Utf8JsonReader reader,
        Type typeToConvert,
        JsonSerializerOptions options
    )
    {
        if (reader.TokenType != JsonTokenType.String)
        {
            throw new JsonException("Expected an ISO-8601 timestamp string.");
        }

        var raw = reader.GetString();
        if (string.IsNullOrWhiteSpace(raw))
        {
            throw new JsonException("Timestamp cannot be empty.");
        }

        if (!ExplicitOffsetPattern().IsMatch(raw))
        {
            throw new JsonException("Timestamp must include an explicit UTC offset.");
        }

        if (
            !DateTimeOffset.TryParse(
                raw,
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind,
                out var parsed
            )
        )
        {
            throw new JsonException("Invalid ISO-8601 timestamp.");
        }

        return parsed;
    }

    public override void Write(
        Utf8JsonWriter writer,
        DateTimeOffset value,
        JsonSerializerOptions options
    )
    {
        var utc = value.ToUniversalTime();
        var format =
            utc.Ticks % TimeSpan.TicksPerSecond == 0
                ? "yyyy-MM-dd'T'HH:mm:ss'Z'"
                : "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'";
        writer.WriteStringValue(utc.ToString(format, CultureInfo.InvariantCulture));
    }
}

public interface IOptionalValue
{
    bool HasValue { get; }

    object? BoxedValue { get; }
}

/// <summary>
/// Represents an optional RFC 7396 JSON Merge Patch property.
/// Default value indicates the field was omitted from the JSON payload.
/// </summary>
public readonly struct PatchField<T> : IOptionalValue
{
    private readonly T _value;

    public PatchField(T value)
    {
        HasValue = true;
        _value = value;
    }

    public bool HasValue { get; }

    public T Value =>
        HasValue
            ? _value
            : throw new InvalidOperationException("PatchField value was not provided.");

    public object? BoxedValue => HasValue ? _value : null;

    public static implicit operator PatchField<T>(T value) => new(value);
}

public sealed class OptionalJsonConverterFactory : JsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert) =>
        typeToConvert.IsGenericType
        && typeToConvert.GetGenericTypeDefinition() == typeof(PatchField<>);

    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options)
    {
        var innerType = typeToConvert.GetGenericArguments()[0];
        var allowsNull = Nullable.GetUnderlyingType(innerType) is not null;
        var converterType = typeof(OptionalJsonConverter<>).MakeGenericType(innerType);
        return (JsonConverter)Activator.CreateInstance(converterType, [allowsNull])!;
    }
}

public sealed class OptionalJsonConverter<T>(bool allowsNullValueType)
    : JsonConverter<PatchField<T>>
{
    public override bool HandleNull => true;

    public override PatchField<T> Read(
        ref Utf8JsonReader reader,
        Type typeToConvert,
        JsonSerializerOptions options
    )
    {
        if (reader.TokenType == JsonTokenType.Null)
        {
            if (!allowsNullValueType && default(T) is not null)
            {
                throw new JsonException("Field cannot be null.");
            }

            // Reference types inside PatchField<T> check nullability via InputValidator; default value types reject null above.
            return new PatchField<T>(default!);
        }

        var value = JsonSerializer.Deserialize<T>(ref reader, options);
        if (value is null && !allowsNullValueType)
        {
            return new PatchField<T>(default!);
        }

        return new PatchField<T>(value!);
    }

    public override void Write(
        Utf8JsonWriter writer,
        PatchField<T> value,
        JsonSerializerOptions options
    )
    {
        if (!value.HasValue)
        {
            writer.WriteNullValue();
            return;
        }

        JsonSerializer.Serialize(writer, value.Value, options);
    }
}
