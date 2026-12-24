using System.Numerics;
using FanFan.Api.Common;
using FanFan.Api.Data;
using FanFan.Api.Integrations.Messaging;
using FanFan.Api.Integrations.Vk;
using Microsoft.EntityFrameworkCore;

namespace FanFan.Api.Features.Notifications;

public sealed partial class VkSender(
    FanFanDbContext db,
    ChannelSender delivery,
    IVkCommunityClient vkClient,
    ILogger<ChannelSender> logger
)
{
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

    public async Task SendVkAsync(Guid notificationId, CancellationToken ct)
    {
        var notification = await delivery.LoadDeliverableNotificationAsync(notificationId, ct);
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
                            link = delivery.BuildPublicUrl(notification.Path),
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
            await delivery.SwitchOffMessengerAsync(notification.UserId, SocialProvider.Vk, ct);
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
