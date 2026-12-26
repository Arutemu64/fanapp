using System.Buffers.Text;
using FanFan.Api.Data;
using FanFan.Api.Integrations.Messaging;
using FanFan.Api.Integrations.Push;
using Microsoft.EntityFrameworkCore;

namespace FanFan.Api.Features.Notifications;

public sealed partial class PushSender(
    FanFanDbContext db,
    ChannelSender delivery,
    IWebPushClient webPushClient,
    TimeProvider clock,
    ILogger<ChannelSender> logger
)
{
    private static readonly TimeSpan DefaultPushTtl = TimeSpan.FromHours(1);

    [LoggerMessage(
        3,
        LogLevel.Error,
        "Push service rejected notification {NotificationId} with status {StatusCode}"
    )]
    private static partial void LogPushRejected(
        ILogger logger,
        Guid notificationId,
        int statusCode
    );

    [LoggerMessage(
        4,
        LogLevel.Warning,
        "Push service throttled or failed notification {NotificationId} (status {StatusCode}, retry in {RetryAfter}s)"
    )]
    private static partial void LogPushRetrying(
        ILogger logger,
        Guid notificationId,
        int statusCode,
        int retryAfter
    );

    [LoggerMessage(
        5,
        LogLevel.Warning,
        "Unexpected push status {StatusCode} for notification {NotificationId}"
    )]
    private static partial void LogPushUnexpected(
        ILogger logger,
        Guid notificationId,
        int statusCode
    );

    public async Task SendPushAsync(Guid notificationId, Guid deviceId, CancellationToken ct)
    {
        var notification = await delivery.LoadDeliverableNotificationAsync(notificationId, ct);
        webPushClient.EnsureAvailable();

        var subscription = await db
            .PushSubscriptions.AsNoTracking()
            .SingleOrDefaultAsync(s => s.Id == deviceId && s.UserId == notification.UserId, ct)
            ?? throw new UserNotReachableException();

        var topic = TopicFor(notification);
        var payload = new
        {
            web_push = 8030,
            mutable = true,
            notification = new
            {
                title = NotificationHtml.ToPlainText(notification.Title),
                body = NotificationHtml.ToPlainText(notification.Body),
                navigate = delivery.BuildPublicUrl(notification.Path),
                tag = topic ?? notification.Id.ToString(),
                renotify = topic is not null,
                data = new { test = notification.Type == NotificationType.Test },
            },
        };

        var now = clock.GetUtcNow();
        var ttl = DefaultPushTtl;
        if (
            NotificationTypeRules.RemainingLifetime(
                notification.Type,
                notification.CreatedAt,
                now
            ) is
            { } remaining
        )
        {
            if (remaining <= TimeSpan.Zero)
            {
                throw new UserNotReachableException("NotificationExpired");
            }
            ttl = remaining;
        }

        var urgency = notification.Type.IsTimeSensitive() ? "high" : "normal";
        var result = await webPushClient.SendAsync(
            new WebPushSubscriptionData(
                subscription.Endpoint,
                subscription.P256dh,
                subscription.Auth
            ),
            payload,
            (int)ttl.TotalSeconds,
            urgency,
            topic,
            ct
        );

        await HandlePushResultAsync(notification.Id, subscription.Id, result, ct);
    }

    private async Task HandlePushResultAsync(
        Guid notificationId,
        Guid subscriptionId,
        WebPushResult result,
        CancellationToken ct
    )
    {
        var status = result.StatusCode;
        if (status is StatusCodes.Status404NotFound or StatusCodes.Status410Gone)
        {
            await db.PushSubscriptions.Where(s => s.Id == subscriptionId).ExecuteDeleteAsync(ct);
            throw new UserNotReachableException("PushSubscriptionGone");
        }

        if (
            status
            is StatusCodes.Status400BadRequest
                or StatusCodes.Status401Unauthorized
                or StatusCodes.Status403Forbidden
        )
        {
            LogPushRejected(logger, notificationId, status);
            throw new NotificationChannelUnavailableException();
        }

        if (
            status == StatusCodes.Status429TooManyRequests
            || status >= StatusCodes.Status500InternalServerError
        )
        {
            var retryAfter = result.RetryAfterSeconds ?? 5;
            LogPushRetrying(logger, notificationId, status, retryAfter);
            throw new NotificationRetryAfterException(retryAfter);
        }

        if (status >= StatusCodes.Status400BadRequest)
        {
            LogPushUnexpected(logger, notificationId, status);
            throw new UserNotReachableException();
        }
    }

    private static string? TopicFor(NotificationEntity notification)
    {
        if (
            notification.Type == NotificationType.ScheduleSubscription
            && notification.EventId is { } eventId
        )
        {
            return "sub" + Base64Url.EncodeToString(eventId.ToByteArray(bigEndian: true));
        }

        return
            notification.Type == NotificationType.ScheduleChange
            && notification.CurrentEventId != null
            ? "schedule"
            : null;
    }
}
