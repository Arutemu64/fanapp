namespace FanFan.Api.Integrations.Messaging;

public sealed class UserNotReachableException(string? message = null, Exception? inner = null)
    : Exception(message ?? "Recipient cannot be reached.", inner);

public sealed class UserRevokedChannelException(string? message = null, Exception? inner = null)
    : Exception(message ?? "Recipient revoked the notification channel.", inner);

public sealed class NotificationChannelUnavailableException(
    string? message = null,
    Exception? inner = null
) : Exception(message ?? "Notification channel is unavailable or misconfigured.", inner);

public sealed class NotificationRetryAfterException(
    int retryAfterSeconds,
    string? message = null,
    Exception? inner = null
) : Exception(message ?? $"Notification throttled; retry after {retryAfterSeconds}s.", inner)
{
    public int RetryAfterSeconds { get; } = Math.Max(1, retryAfterSeconds);
}
