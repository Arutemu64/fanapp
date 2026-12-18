using System.Text.Json;
using FanFan.Api.Data;
using Microsoft.AspNetCore.WebUtilities;

namespace FanFan.Api.Common;

public static class KeysetCursor
{
    public sealed record Token(DateTimeOffset T, Guid Id);

    public static string Encode(DateTimeOffset createdAt, Guid id) =>
        WebEncoders.Base64UrlEncode(
            JsonSerializer.SerializeToUtf8Bytes(
                new Token(createdAt.ToUniversalTime(), id),
                FanFanJson.DefaultOptions
            )
        );

    public static Token Decode(string raw)
    {
        try
        {
            var data = WebEncoders.Base64UrlDecode(raw);
            var cursor = JsonSerializer.Deserialize<Token>(data, FanFanJson.DefaultOptions);
            if (cursor is null || cursor.T == default || cursor.Id == Guid.Empty)
            {
                throw new ConstraintViolationException(ErrorCodes.InvalidPageCursor);
            }

            return cursor with
            {
                T = cursor.T.ToUniversalTime(),
            };
        }
        catch (Exception ex) when (ex is FormatException or JsonException)
        {
            throw new ConstraintViolationException(ErrorCodes.InvalidPageCursor);
        }
    }

    public static void ValidatePageQuery(int limit, string? cursor, string? q = null)
    {
        if (limit is < 1 or > 100)
        {
            throw new InputValidationException([
                new ValidationErrorDetail(
                    ["query", "limit"],
                    "value_error",
                    new Dictionary<string, object>(StringComparer.Ordinal)
                ),
            ]);
        }

        if (cursor?.Length > 200)
        {
            throw new InputValidationException([
                new ValidationErrorDetail(
                    ["query", "cursor"],
                    "string_too_long",
                    new Dictionary<string, object>(StringComparer.Ordinal) { ["max_length"] = 200 }
                ),
            ]);
        }

        if (q?.Length > 100)
        {
            throw new InputValidationException([
                new ValidationErrorDetail(
                    ["query", "q"],
                    "string_too_long",
                    new Dictionary<string, object>(StringComparer.Ordinal) { ["max_length"] = 100 }
                ),
            ]);
        }
    }

    public static string EscapeLikePattern(string term) =>
        "%"
        + term.Trim()
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("%", "\\%", StringComparison.Ordinal)
            .Replace("_", "\\_", StringComparison.Ordinal)
        + "%";
}

public static class SyncSourcesCatalog
{
    public static readonly IReadOnlyList<SyncSource> All = [SyncSource.Cosplay2, SyncSource.Tcloud];

    public static string ToWireValue(SyncSource source) =>
        source switch
        {
            SyncSource.Cosplay2 => "cosplay2",
            SyncSource.Tcloud => "tcloud",
            _ => throw new ArgumentOutOfRangeException(
                nameof(source),
                source,
                "Unknown sync source."
            ),
        };

    public static bool TryParse(string? raw, out SyncSource source)
    {
        switch (raw)
        {
            case "cosplay2":
                source = SyncSource.Cosplay2;
                return true;
            case "tcloud":
                source = SyncSource.Tcloud;
                return true;
            default:
                source = default;
                return false;
        }
    }
}
