using FanFan.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace FanFan.Api.Features.Notifications;

public sealed record PurgeNotifications;

/// <summary>
/// Retention job: removes notifications older than the configured retention period.
/// </summary>
public static partial class PurgeNotificationsHandler
{
    public const int RetentionDays = 30;

    [LoggerMessage(
        1,
        LogLevel.Information,
        "Notification retention purged {NotificationCount} old notifications"
    )]
    private static partial void LogPurged(ILogger logger, int notificationCount);

    public static async Task Handle(
        PurgeNotifications message,
        FanFanDbContext db,
        TimeProvider clock,
        ILogger<PurgeNotifications> logger,
        CancellationToken ct
    )
    {
        var cutoff = clock.GetUtcNow().AddDays(-RetentionDays);
        var deleted = await db
            .Notifications.Where(n => n.CreatedAt < cutoff)
            .ExecuteDeleteAsync(ct);

        LogPurged(logger, deleted);
    }
}
