using System.Buffers.Text;
using System.Net;
using System.Numerics;
using FanFan.Api.Common;
using FanFan.Api.Configuration;
using FanFan.Api.Data;
using FanFan.Api.Integrations.Messaging;
using FanFan.Api.Integrations.Push;
using FanFan.Api.Integrations.Telegram;
using FanFan.Api.Integrations.Vk;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace FanFan.Api.Features.Notifications;

public sealed partial class ChannelSender(
    FanFanDbContext db,
    ITelegramBotClient telegramClient,
    IVkCommunityClient vkClient,
    IWebPushClient webPushClient,
    IOptions<FanFanOptions> options,
    TimeProvider clock,
    ILogger<ChannelSender> logger
)
{
    private static readonly TimeSpan DefaultPushTtl = TimeSpan.FromHours(1);

    [LoggerMessage(
        1,
        LogLevel.Information,
        "Messenger notifications switched off for user {UserId} ({Provider})"
    )]
    private static partial void LogMessengerDisabled(ILogger logger, Guid userId, string provider);

    [LoggerMessage(
        2,
        LogLevel.Warning,
        "Failed to delete VK group copy of notification {NotificationId}"
    )]
    private static partial void LogVkDeleteFailed(
        ILogger logger,
        Guid notificationId,
        Exception exception
    );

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

    public async Task SendTelegramAsync(Guid notificationId, CancellationToken ct)
    {
        var notification = await LoadDeliverableNotificationAsync(notificationId, ct);
        var settings = await db
            .Users.AsNoTracking()
            .Where(u => u.Id == notification.UserId)
            .Select(u => new { u.ReceiveTelegramNotifications })
            .SingleOrDefaultAsync(ct)
            ?? throw new UserNotReachableException();

        if (!settings.ReceiveTelegramNotifications)
        {
            throw new UserNotReachableException();
        }

        try
        {
            await SendTelegramMessageAsync(notification, ct);
        }
        catch (UserRevokedChannelException)
        {
            await SwitchOffMessengerAsync(notification.UserId, SocialProvider.Telegram, ct);
            throw;
        }
    }

    public Task SendTelegramConfirmationAsync(Guid userId, CancellationToken ct)
    {
        var confirmation = new NotificationEntity
        {
            Id = Guid.CreateVersion7(),
            UserId = userId,
            Title = "Уведомления включены",
            Body = "Сюда будут приходить уведомления ФАН ФАН.",
            Type = NotificationType.Test,
            Path = "/profile/notifications",
            MailingId = null,
            CreatedAt = clock.GetUtcNow(),
            UpdatedAt = clock.GetUtcNow(),
        };
        return SendTelegramMessageAsync(confirmation, ct);
    }

    public async Task SendVkAsync(Guid notificationId, CancellationToken ct)
    {
        var notification = await LoadDeliverableNotificationAsync(notificationId, ct);
        var settings = await db
            .Users.AsNoTracking()
            .Where(u => u.Id == notification.UserId)
            .Select(u => new { u.ReceiveVkNotifications })
            .SingleOrDefaultAsync(ct)
            ?? throw new UserNotReachableException();

        if (!settings.ReceiveVkNotifications)
        {
            throw new UserNotReachableException();
        }

        var providerUserId = await db
            .SocialIdentities.AsNoTracking()
            .Where(s => s.UserId == notification.UserId && s.Provider == "vk")
            .Select(s => (long?)s.ProviderUserId)
            .SingleOrDefaultAsync(ct)
            ?? throw new UserNotReachableException();

        var body = NotificationHtml.ToVkText(notification.Body);
        var messageText = $"🔔 {notification.Title.ToUpperInvariant()}\n\n{body}";
        var keyboard = new
        {
            inline = true,
            buttons = new[]
            {
                new[]
                {
                    new
                    {
                        action = new
                        {
                            type = "open_link",
                            link = BuildPublicUrl(notification.Path),
                            label = NotificationFormatting.ButtonLabelFor(notification.Path),
                        },
                    },
                },
            },
        };

        long messageId;
        try
        {
            messageId = await vkClient.SendMessageAsync(
                providerUserId,
                messageText,
                VkRandomIdFor(notification.Id),
                keyboard,
                ct
            );
        }
        catch (UserRevokedChannelException)
        {
            await SwitchOffMessengerAsync(notification.UserId, SocialProvider.Vk, ct);
            throw;
        }

        try
        {
            await vkClient.DeleteMessageAsync(messageId, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogVkDeleteFailed(logger, notification.Id, ex);
        }
    }

    public async Task SendPushAsync(Guid notificationId, Guid deviceId, CancellationToken ct)
    {
        var notification = await LoadDeliverableNotificationAsync(notificationId, ct);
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
                navigate = BuildPublicUrl(notification.Path),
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
            ttl = remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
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

    private async Task SendTelegramMessageAsync(
        NotificationEntity notification,
        CancellationToken ct
    )
    {
        var providerUserId = await db
            .SocialIdentities.AsNoTracking()
            .Where(s => s.UserId == notification.UserId && s.Provider == "telegram")
            .Select(s => (long?)s.ProviderUserId)
            .SingleOrDefaultAsync(ct)
            ?? throw new UserNotReachableException();

        var escapedTitle = WebUtility.HtmlEncode(notification.Title.ToUpperInvariant());
        var text = $"<b>🔔 {escapedTitle}</b>\n\n{notification.Body}";
        var replyMarkup = new
        {
            inline_keyboard = new[]
            {
                new[]
                {
                    new
                    {
                        text = NotificationFormatting.ButtonLabelFor(notification.Path),
                        url = BuildPublicUrl(notification.Path),
                        style = "primary",
                    },
                },
            },
        };

        await telegramClient.SendMessageAsync(providerUserId, text, replyMarkup, ct);
    }

    private async Task<NotificationEntity> LoadDeliverableNotificationAsync(
        Guid notificationId,
        CancellationToken ct
    )
    {
        var notification = await db
            .Notifications.AsNoTracking()
            .SingleOrDefaultAsync(n => n.Id == notificationId, ct)
            ?? throw new UserNotReachableException("NotificationNotFound");

        if (
            NotificationTypeRules.IsStale(
                notification.Type,
                notification.CreatedAt,
                clock.GetUtcNow()
            )
        )
        {
            throw new UserNotReachableException("NotificationExpired");
        }

        if (notification.Type.IsReplacedByLater())
        {
            var superseded = await db
                .Notifications.AsNoTracking()
                .AnyAsync(
                    n =>
                        n.UserId == notification.UserId
                        && n.Type == notification.Type
                        && n.CreatedAt > notification.CreatedAt
                        && n.MailingId != notification.MailingId,
                    ct
                );
            if (superseded)
            {
                throw new UserNotReachableException("NotificationSuperseded");
            }
        }

        if (notification.MailingId is { } mailingId)
        {
            var status = await db
                .Mailings.AsNoTracking()
                .Where(m => m.Id == mailingId)
                .Select(m => (MailingStatus?)m.Status)
                .SingleOrDefaultAsync(ct)
                ?? throw new UserNotReachableException("MailingNotFound");

            if (status == MailingStatus.Cancelled)
            {
                throw new UserNotReachableException("MailingAlreadyCancelled");
            }
        }

        return notification;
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

    private async Task SwitchOffMessengerAsync(
        Guid userId,
        SocialProvider provider,
        CancellationToken ct
    )
    {
        var now = clock.GetUtcNow();
        if (provider == SocialProvider.Telegram)
        {
            await db
                .Users.Where(u => u.Id == userId)
                .ExecuteUpdateAsync(
                    s =>
                        s.SetProperty(u => u.ReceiveTelegramNotifications, valueExpression: false)
                            .SetProperty(u => u.UpdatedAt, now),
                    ct
                );
        }
        else
        {
            await db
                .Users.Where(u => u.Id == userId)
                .ExecuteUpdateAsync(
                    s =>
                        s.SetProperty(u => u.ReceiveVkNotifications, valueExpression: false)
                            .SetProperty(u => u.UpdatedAt, now),
                    ct
                );
        }

        LogMessengerDisabled(logger, userId, SocialProvidersCatalog.ToWireValue(provider));
    }

    private string BuildPublicUrl(string? path)
    {
        var baseUrl = options.Value.Web.NormalizedPublicUrl().TrimEnd('/');
        var normalizedPath =
            string.IsNullOrEmpty(path) ? "/"
            : path.StartsWith('/') ? path
            : "/" + path;
        return baseUrl + normalizedPath;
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

        return notification.Type switch
        {
            NotificationType.ScheduleChange => "schedule",
            NotificationType.ScheduleSubscription => "subscription",
            NotificationType.Broadcast => "broadcast",
            _ => null,
        };
    }

    private static int VkRandomIdFor(Guid notificationId)
    {
        var value = new BigInteger(
            notificationId.ToByteArray(bigEndian: true),
            isUnsigned: true,
            isBigEndian: true
        );
        return (int)(value % int.MaxValue) + 1;
    }
}
