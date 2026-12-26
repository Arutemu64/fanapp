namespace FanFan.Api.Common;

public abstract class AppException(
    string code,
    int statusCode,
    IReadOnlyDictionary<string, object?>? extensions = null
) : Exception(code)
{
    public string Code { get; } = code;

    public int StatusCode { get; } = statusCode;

    public IReadOnlyDictionary<string, object?> Extensions { get; } =
        extensions ?? new Dictionary<string, object?>(StringComparer.Ordinal);
}

public class ConstraintViolationException(
    string code,
    IReadOnlyDictionary<string, object?>? extensions = null
) : AppException(code, StatusCodes.Status400BadRequest, extensions);

public class AuthenticationAppException(
    string code = ErrorCodes.AuthenticationError,
    IReadOnlyDictionary<string, object?>? extensions = null
) : AppException(code, StatusCodes.Status401Unauthorized, extensions);

public class AccessDeniedException(
    string code = ErrorCodes.AccessDenied,
    IReadOnlyDictionary<string, object?>? extensions = null
) : AppException(code, StatusCodes.Status403Forbidden, extensions);

public class NotFoundException(string code, IReadOnlyDictionary<string, object?>? extensions = null)
    : AppException(code, StatusCodes.Status404NotFound, extensions);

public class ConflictException(string code, IReadOnlyDictionary<string, object?>? extensions = null)
    : AppException(code, StatusCodes.Status409Conflict, extensions);

public class RateLimitedException(
    string code,
    int retryAfterSeconds,
    IReadOnlyDictionary<string, object?>? extraExtensions = null
)
    : AppException(
        code,
        StatusCodes.Status429TooManyRequests,
        BuildRateLimitExtensions(retryAfterSeconds, extraExtensions)
    )
{
    public int RetryAfterSeconds { get; } = retryAfterSeconds;

    private static Dictionary<string, object?> BuildRateLimitExtensions(
        int retryAfterSeconds,
        IReadOnlyDictionary<string, object?>? extra
    )
    {
        var merged = extra is null
            ? new Dictionary<string, object?>(StringComparer.Ordinal)
            : new Dictionary<string, object?>(extra, StringComparer.Ordinal);
        merged["retryAfter"] = retryAfterSeconds;
        return merged;
    }
}

public class UpstreamServiceException(
    string code,
    IReadOnlyDictionary<string, object?>? extensions = null
) : AppException(code, StatusCodes.Status502BadGateway, extensions);

public sealed class InputValidationException : Exception
{
    public InputValidationException(string field, string message = "Invalid value.")
        : base(ErrorCodes.ValidationError)
    {
        Errors = new Dictionary<string, string[]>(StringComparer.Ordinal) { [field] = [message] };
    }

    public InputValidationException(IReadOnlyDictionary<string, string[]> errors)
        : base(ErrorCodes.ValidationError)
    {
        Errors = errors;
    }

    public IReadOnlyDictionary<string, string[]> Errors { get; }
}
