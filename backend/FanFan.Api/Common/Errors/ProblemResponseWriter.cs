using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;

namespace FanFan.Api.Common;

public static class ProblemResponseWriter
{
    public const string MediaType = "application/problem+json";

    public static void Customize(ProblemDetailsContext context) =>
        Apply(context.HttpContext, context.ProblemDetails);

    public static Task WriteAsync(
        HttpContext context,
        int statusCode,
        string code,
        IReadOnlyDictionary<string, object?>? extensions = null
    )
    {
        var problem = new ProblemDetails { Status = statusCode };
        if (extensions is not null)
        {
            foreach (var (key, value) in extensions)
            {
                problem.Extensions[key] = value;
            }
        }

        Apply(context, problem, code);
        return TypedResults.Problem(problem).ExecuteAsync(context);
    }

    public static Task WriteValidationAsync(
        HttpContext context,
        IReadOnlyDictionary<string, string[]> errors
    )
    {
        var problem = new HttpValidationProblemDetails(
            new Dictionary<string, string[]>(errors, StringComparer.Ordinal)
        )
        {
            Status = StatusCodes.Status400BadRequest,
        };

        Apply(context, problem, ErrorCodes.ValidationError);
        return TypedResults.Problem(problem).ExecuteAsync(context);
    }

    private static string NormalizeFieldPath(string? rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath) || rawPath == "$")
        {
            return string.Empty;
        }

        var trimmed = rawPath.StartsWith("$.", StringComparison.Ordinal)
            ? rawPath[2..]
            : rawPath.TrimStart('$', '.');
        if (trimmed.Length == 0)
        {
            return string.Empty;
        }

        var segments = trimmed.Split('.');
        for (var i = 0; i < segments.Length; i++)
        {
            var segment = segments[i];
            var bracketIndex = segment.IndexOf('[', StringComparison.Ordinal);
            segments[i] = bracketIndex switch
            {
                0 => segment,
                > 0 => FanFanJson.PropertyName(segment[..bracketIndex]) + segment[bracketIndex..],
                _ => FanFanJson.PropertyName(segment),
            };
        }

        return string.Join('.', segments);
    }

    private static void Apply(
        HttpContext context,
        ProblemDetails problem,
        string? explicitCode = null
    )
    {
        var status = problem.Status
            ?? (
                context.Response.StatusCode >= StatusCodes.Status400BadRequest
                    ? context.Response.StatusCode
                    : StatusCodes.Status500InternalServerError
            );
        problem.Status = status;

        if (
            problem is HttpValidationProblemDetails validation
            && !problem.Extensions.ContainsKey("code")
        )
        {
            var normalized = new Dictionary<string, string[]>(StringComparer.Ordinal);
            foreach (var (key, messages) in validation.Errors)
            {
                normalized[NormalizeFieldPath(key)] = messages;
            }

            validation.Errors = normalized;

            explicitCode ??= ErrorCodes.ValidationError;
        }

        string code;
        if (explicitCode is not null)
        {
            code = explicitCode;
            problem.Extensions["code"] = code;
        }
        else if (
            problem.Extensions.TryGetValue("code", out var existing)
            && existing is string existingCode
            && existingCode.Length > 0
        )
        {
            code = existingCode;
        }
        else
        {
            code = status switch
            {
                StatusCodes.Status401Unauthorized => ErrorCodes.UserNotAuthenticated,
                StatusCodes.Status403Forbidden => ErrorCodes.AccessDenied,
                StatusCodes.Status500InternalServerError => ErrorCodes.InternalError,
                _ => ErrorCodes.HttpError,
            };
            problem.Extensions["code"] = code;
        }

        problem.Type = "/problems/" + code.ToLowerInvariant().Replace('_', '-');
        if (string.IsNullOrEmpty(problem.Title))
        {
            var phrase = ReasonPhrases.GetReasonPhrase(status);
            problem.Title = phrase.Length > 0 ? phrase : "Error";
        }

        problem.Extensions.Remove("traceId");
        problem.Extensions["requestId"] = context.GetRequestId();

        if (
            problem.Extensions.TryGetValue("retryAfter", out var seconds)
            && seconds is int retryAfter
        )
        {
            context.Response.Headers.RetryAfter = retryAfter.ToString(CultureInfo.InvariantCulture);
        }
    }
}
