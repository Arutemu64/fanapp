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

/// <summary>
/// Paces outbound provider calls across concurrent workers to stay within per-second quotas.
/// </summary>
public class SendRateLimiter(double requestsPerSecond, TimeProvider? clock = null)
{
    private readonly TimeSpan _interval = TimeSpan.FromSeconds(1.0 / requestsPerSecond);
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly Lock _gate = new();
    private DateTimeOffset _nextSlot = DateTimeOffset.MinValue;

    public async Task WaitAsync(CancellationToken ct)
    {
        TimeSpan delay;
        lock (_gate)
        {
            var now = _clock.GetUtcNow();
            var slot = _nextSlot > now ? _nextSlot : now;
            _nextSlot = slot + _interval;
            delay = slot - now;
        }

        if (delay > TimeSpan.Zero)
        {
            await Task.Delay(delay, _clock, ct);
        }
    }
}
