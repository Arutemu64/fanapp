using System.Security.Claims;
using System.Text.RegularExpressions;

namespace FanFan.Api.Common;

public static partial class RequestContextMiddlewareExtensions
{
    public const string RequestIdHeader = "X-Request-ID";
    public const string RequestIdItemKey = "fanfan.request_id";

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
                    ["request_id"] = requestId.ReplaceLineEndings(string.Empty),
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
                ErrorCodes.HttpError,
                cancellationToken: context.RequestAborted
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

/// <summary>
/// Catches domain, validation and unhandled exceptions inside the middleware stack so 4xx/5xx
/// responses retain CORS, X-Request-ID, Cache-Control and security headers.
/// </summary>
public sealed partial class ProblemExceptionMiddleware(
    RequestDelegate next,
    ILogger<ProblemExceptionMiddleware> logger
)
{
    [LoggerMessage(3, LogLevel.Error, "Unhandled exception while handling request")]
    private static partial void Unhandled(ILogger logger, Exception exception);

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (InputValidationException ex) when (!context.Response.HasStarted)
        {
            await ProblemResponseWriter.WriteValidationAsync(
                context,
                ex.Errors,
                context.RequestAborted
            );
        }
        catch (AppException ex) when (!context.Response.HasStarted)
        {
            if (ex.StatusCode == StatusCodes.Status500InternalServerError)
            {
                await WriteInternalErrorAsync(context, ex);
                return;
            }

            await ProblemResponseWriter.WriteAsync(
                context,
                ex.StatusCode,
                ex.Code,
                extensions: ex.Extensions,
                cancellationToken: context.RequestAborted
            );
        }
        catch (BadHttpRequestException ex) when (!context.Response.HasStarted)
        {
            var statusCode = ex.StatusCode is >= 400 and <= 599
                ? ex.StatusCode
                : StatusCodes.Status400BadRequest;
            await ProblemResponseWriter.WriteAsync(
                context,
                statusCode,
                ErrorCodes.HttpError,
                cancellationToken: context.RequestAborted
            );
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            // Client disconnected; nothing left to write.
        }
        catch (Exception ex) when (!context.Response.HasStarted)
        {
            await WriteInternalErrorAsync(context, ex);
        }
    }

    private Task WriteInternalErrorAsync(HttpContext context, Exception ex)
    {
        Unhandled(logger, ex);
        return ProblemResponseWriter.WriteAsync(
            context,
            StatusCodes.Status500InternalServerError,
            ErrorCodes.InternalError,
            requestId: context.GetRequestId(),
            cancellationToken: context.RequestAborted
        );
    }
}
