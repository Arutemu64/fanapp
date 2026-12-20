using System.Globalization;

namespace FanFan.Api.Common;

public sealed record ValidationErrorDetail(
    IReadOnlyList<object> Loc,
    string Type,
    IReadOnlyDictionary<string, object> Ctx
);

public static class ProblemResponseWriter
{
    public const string MediaType = "application/problem+json";

    public static Task WriteAsync(
        HttpContext context,
        int statusCode,
        string code,
        IReadOnlyDictionary<string, object?>? extensions = null
    )
    {
        if (
            extensions?.TryGetValue("retryAfter", out var seconds) == true
            && seconds is int retryAfter
        )
        {
            context.Response.Headers.RetryAfter = retryAfter.ToString(CultureInfo.InvariantCulture);
        }

        var result = TypedResults.Problem(
            statusCode: statusCode,
            extensions: extensions,
            type: "/problems/" + code.ToLowerInvariant().Replace('_', '-')
        );
        result.ProblemDetails.Extensions["code"] = code;
        return result.ExecuteAsync(context);
    }

    public static Task WriteValidationAsync(
        HttpContext context,
        IReadOnlyList<ValidationErrorDetail> errors
    )
    {
        var fields = errors.GroupBy(
            error => string.Join(".", error.Loc.Skip(1)),
            StringComparer.Ordinal
        );
        var problem = new HttpValidationProblemDetails(
            fields.ToDictionary(
                group => group.Key,
                group => group.Select(error => error.Type).ToArray(),
                StringComparer.Ordinal
            )
        );
        problem.Extensions["code"] = ErrorCodes.ValidationError;
        problem.Extensions["limits"] = fields
            .Where(group => group.First().Ctx.Count > 0)
            .ToDictionary(group => group.Key, group => group.First().Ctx, StringComparer.Ordinal);
        return TypedResults.Problem(problem).ExecuteAsync(context);
    }
}
