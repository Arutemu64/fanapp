using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.WebUtilities;

namespace FanFan.Api.Common;

public sealed record ValidationErrorDetail(
    IReadOnlyList<object> Loc,
    string Type,
    IReadOnlyDictionary<string, object> Ctx
);

public sealed class FanFanProblemDetails
{
    public required string Type { get; init; }

    public required string Title { get; init; }

    public required int Status { get; init; }

    public required string Code { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? RequestId { get; init; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extensions { get; init; }
}

public static class ProblemResponseWriter
{
    public const string MediaType = "application/problem+json";

    public static string ProblemType(string code) =>
        "/problems/" + code.ToLowerInvariant().Replace('_', '-');

    public static string ProblemTitle(int statusCode)
    {
        var phrase = ReasonPhrases.GetReasonPhrase(statusCode);
        return string.IsNullOrEmpty(phrase) ? "Error" : phrase;
    }

    public static FanFanProblemDetails Create(
        int statusCode,
        string code,
        string? requestId = null,
        IReadOnlyDictionary<string, object?>? extensions = null
    )
    {
        Dictionary<string, JsonElement>? serializedExtensions = null;
        if (extensions is { Count: > 0 })
        {
            serializedExtensions = new Dictionary<string, JsonElement>(
                extensions.Count,
                StringComparer.Ordinal
            );
            foreach (var (key, value) in extensions)
            {
                serializedExtensions[key] = JsonSerializer.SerializeToElement(
                    value,
                    FanFanJson.DefaultOptions
                );
            }
        }

        return new FanFanProblemDetails
        {
            Type = ProblemType(code),
            Title = ProblemTitle(statusCode),
            Status = statusCode,
            Code = code,
            RequestId = requestId,
            Extensions = serializedExtensions,
        };
    }

    public static async Task WriteAsync(
        HttpContext context,
        int statusCode,
        string code,
        string? requestId = null,
        IReadOnlyDictionary<string, object?>? extensions = null,
        CancellationToken cancellationToken = default
    )
    {
        if (
            extensions is not null
            && extensions.TryGetValue("retry_after", out var retryAfterObj)
            && retryAfterObj is int retryAfter
        )
        {
            context.Response.Headers.RetryAfter = retryAfter.ToString(CultureInfo.InvariantCulture);
        }

        var problem = Create(statusCode, code, requestId, extensions);
        context.Response.StatusCode = statusCode;
        context.Response.ContentType = MediaType;
        await JsonSerializer.SerializeAsync(
            context.Response.Body,
            problem,
            FanFanJson.DefaultOptions,
            cancellationToken
        );
    }

    public static Task WriteValidationAsync(
        HttpContext context,
        IReadOnlyList<ValidationErrorDetail> errors,
        CancellationToken cancellationToken = default
    )
    {
        var extensions = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["errors"] = errors,
        };
        return WriteAsync(
            context,
            StatusCodes.Status422UnprocessableEntity,
            ErrorCodes.ValidationError,
            extensions: extensions,
            cancellationToken: cancellationToken
        );
    }
}
