using System.Net;
using FanFan.Api.Common;
using FanFan.Api.Data;
using FanFan.Api.Integrations.Messaging;
using FanFan.Api.Integrations.Telegram;
using Microsoft.EntityFrameworkCore;

namespace FanFan.Api.Features.Notifications;

public sealed class TelegramSender(
    FanFanDbContext db,
    ChannelSender delivery,
    ITelegramBotClient telegramClient,
    TimeProvider clock
)
{
    public async Task SendTelegramAsync(Guid notificationId, CancellationToken ct)
    {
        var notification = await delivery.LoadDeliverableNotificationAsync(notificationId, ct);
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
            await delivery.SwitchOffMessengerAsync(
                notification.UserId,
                SocialProvider.Telegram,
                ct
            );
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
                        url = delivery.BuildPublicUrl(notification.Path),
                        style = "primary",
                    },
                },
            },
        };

        await telegramClient.SendMessageAsync(providerUserId, text, replyMarkup, ct);
    }
}
