using FanFan.Api.Common;
using FanFan.Api.Configuration;
using FanFan.Api.Data;
using FanFan.Api.Integrations.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace FanFan.Api.Features.Notifications;

public sealed partial class ChannelSender(
    FanFanDbContext db,
    IOptions<FanFanOptions> options,
    TimeProvider clock,
    ILogger<ChannelSender> logger
)
{
    [LoggerMessage(
        1,
        LogLevel.Information,
        "Messenger notifications switched off for user {UserId} ({Provider})"
    )]
    private static partial void LogMessengerDisabled(ILogger logger, Guid userId, string provider);

    internal async Task<NotificationEntity> LoadDeliverableNotificationAsync(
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

        if (
            notification.CurrentEventId is { } currentId
            && !await db.ScheduleEntries.AnyAsync(e => e.Id == currentId && e.IsCurrent, ct)
        )
        {
            throw new UserNotReachableException("NotificationSuperseded");
        }

        if (notification.IsStageAnnouncement() || notification.EventId != null)
        {
            // Stage snapshots share a topic. Subscription updates replace only the same act.
            var newer = db.VisibleNotifications()
                .Where(n =>
                    n.UserId == notification.UserId
                    && n.Type == notification.Type
                    && n.CreatedAt > notification.CreatedAt
                );
            var superseded = notification.EventId is { } eventId
                ? await newer.AnyAsync(n => n.EventId == eventId, ct)
                : await newer.AnyAsync(n => n.Path == notification.Path, ct);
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

    internal async Task SwitchOffMessengerAsync(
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

    internal string BuildPublicUrl(string? path)
    {
        var baseUrl = options.Value.Web.NormalizedPublicUrl().TrimEnd('/');
        var normalizedPath =
            string.IsNullOrEmpty(path) ? "/"
            : path.StartsWith('/') ? path
            : "/" + path;
        return baseUrl + normalizedPath;
    }
}
