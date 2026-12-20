using System.Security.Claims;
using System.Text.RegularExpressions;

namespace FanFan.Api.Common;

public static partial class RequestContextMiddlewareExtensions
{
    public const string RequestIdHeader = "X-Request-ID";
    public const string RequestIdItemKey = "fanfan.requestId";

    public static string? GetRequestId(this HttpContext context) =>
        context.Items.TryGetValue(RequestIdItemKey, out var value) ? value as string : null;
}

/// <summary>
/// Binds a validated X-Request-ID to logging scopes and echoes it back on every HTTP response.
/// </summary>
public sealed partial class RequestContextMiddleware(
    RequestDelegate next,
    ILogger<RequestContextMiddleware> logger
)
{
    // Use \A...\z because $ matches before a trailing newline in .NET regexes.
    [GeneratedRegex(
        @"\A[A-Za-z0-9._\-]{1,128}\z",
        RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex ValidRequestIdPattern();

    public async Task InvokeAsync(HttpContext context)
    {
        var incoming = context
            .Request.Headers[RequestContextMiddlewareExtensions.RequestIdHeader]
            .FirstOrDefault();
        var requestId =
            !string.IsNullOrEmpty(incoming) && ValidRequestIdPattern().IsMatch(incoming)
                ? incoming
                : Guid.NewGuid().ToString("N");

        context.Items[RequestContextMiddlewareExtensions.RequestIdItemKey] = requestId;
        context.Response.OnStarting(() =>
        {
            context.Response.Headers[RequestContextMiddlewareExtensions.RequestIdHeader] =
                requestId;
            return Task.CompletedTask;
        });

        using (
            logger.BeginScope(
                new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["requestId"] = requestId.ReplaceLineEndings(string.Empty),
                }
            )
        )
        {
            await next(context);
        }
    }
}

/// <summary>
/// Stamps OWASP hardening headers and default-deny HTTP caching (Cache-Control: no-store).
/// </summary>
public sealed class ResponseHardeningMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext context)
    {
        context.Response.OnStarting(() =>
        {
            var headers = context.Response.Headers;
            headers["X-Content-Type-Options"] = "nosniff";
            headers["X-Frame-Options"] = "DENY";
            headers["Content-Security-Policy"] = "frame-ancestors 'none'";
            headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
            if (!headers.ContainsKey("Cache-Control"))
            {
                headers["Cache-Control"] = "no-store";
            }

            return Task.CompletedTask;
        });

        return next(context);
    }
}

/// <summary>
/// Enforces the 10 MiB body limit with an RFC 9457 ProblemDetails 413 response.
/// </summary>
public sealed class RequestSizeLimitMiddleware(RequestDelegate next)
{
    public const long MaxBodySizeBytes = 10L * 1024 * 1024;

    public async Task InvokeAsync(HttpContext context)
    {
        if (context.Request.ContentLength is > MaxBodySizeBytes)
        {
            await ProblemResponseWriter.WriteAsync(
                context,
                StatusCodes.Status413PayloadTooLarge,
                ErrorCodes.HttpError
            );
            return;
        }

        await next(context);
    }
}

/// <summary>
/// Enforces ADR-0038 offline account isolation when a queued mutation supplies X-Expected-User-Id.
/// </summary>
public sealed class ExpectedUserIdMiddleware(RequestDelegate next)
{
    public const string HeaderName = "X-Expected-User-Id";

    public Task InvokeAsync(HttpContext context)
    {
        if (
            context.User.Identity?.IsAuthenticated == true
            && context.Request.Headers.TryGetValue(HeaderName, out var expected)
            && (
                !Guid.TryParse(expected, out var id)
                || !Guid.TryParse(
                    context.User.FindFirstValue(ClaimTypes.NameIdentifier),
                    out var currentId
                )
                || currentId != id
            )
        )
        {
            throw new AccessDeniedException(ErrorCodes.AccessDenied);
        }

        return next(context);
    }
}
