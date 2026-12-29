using FanFan.Api.Common;
using FanFan.Api.Common.Identity;
using FanFan.Api.Data;
using FanFan.Api.Features.Notifications;
using FanFan.Api.Integrations.Messaging;
using FanFan.Api.Integrations.Vk;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FanFan.Api.Features.Users;

public sealed partial class CurrentUserService(
    FanFanDbContext db,
    CurrentUserProvider currentUser,
    SocialAccountService accounts,
    ExpiringStateStore expiringState,
    IVkCommunityClient vkClient,
    TelegramSender telegramSender,
    TimeProvider clock,
    ILogger<CurrentUserService> logger
)
{
    private const int NotificationsCheckCooldownSeconds = 3;

    [LoggerMessage(
        1,
        LogLevel.Information,
        "Messenger notifications enabled for user {UserId} ({Provider})"
    )]
    private static partial void LogMessengerEnabled(ILogger logger, Guid userId, string provider);

    public CurrentUserResponse GetCurrentUser()
    {
        var user = currentUser.RequireUser();
        if (!UserRoles.TryParse(user.Role, out var parsedRole))
        {
            parsedRole = UserRole.Visitor;
        }

        var permissions = new List<PermissionGrant>(user.Permissions.Count);
        foreach (var grant in user.Permissions)
        {
            if (Permissions.TryParse(grant.Permission, out var parsedPermission))
            {
                permissions.Add(parsedPermission);
            }
        }

        var identities = new List<UserSocialIdentityResponse>(user.SocialIdentities.Count);
        foreach (var social in user.SocialIdentities)
        {
            if (SocialProvidersCatalog.TryParse(social.Provider, out var parsedProvider))
            {
                identities.Add(
                    new UserSocialIdentityResponse(
                        parsedProvider,
                        accounts.CanUnlink(user.Email, user.SocialIdentities, social.Provider)
                    )
                );
            }
        }

        UserTicketResponse? ticket = null;
        if (user.Ticket is not null)
        {
            if (!UserRoles.TryParse(user.Ticket.Role, out var parsedTicketRole))
            {
                parsedTicketRole = UserRole.Visitor;
            }

            ticket = new UserTicketResponse(user.Ticket.Id, user.Ticket.Barcode, parsedTicketRole);
        }

        return new CurrentUserResponse(
            user.Id,
            user.Username,
            parsedRole,
            user.Number,
            user.Email,
            user.AvatarSeed,
            user.HashedPassword is not null,
            user.HashedPassword is not null && currentUser.CanRecoverPassword,
            currentUser.RecentlyAuthenticated,
            ticket,
            permissions,
            new UserSettingsResponse(
                user.ReceiveAllAnnouncements,
                user.ReceiveTelegramNotifications,
                user.ReceiveVkNotifications
            ),
            identities
        );
    }

    public async Task<UsernameSuggestionResponse> SuggestUsernameAsync(
        CancellationToken cancellationToken
    )
    {
        _ = currentUser.RequireId();
        var suggestion = await UsernameCatalog.SuggestAvailableAsync(db, cancellationToken);
        return new UsernameSuggestionResponse(suggestion);
    }

    public async Task UpdateProfileAsync(
        UpdateCurrentUserRequest input,
        CancellationToken cancellationToken
    )
    {
        var user = currentUser.RequireUser();
        var changed = false;

        if (input.Username.HasValue)
        {
            UsernameCatalog.EnsureClean(input.Username.Value);
            user.Username = input.Username.Value;
            changed = true;
        }

        if (input.AvatarSeed.HasValue)
        {
            user.AvatarSeed = input.AvatarSeed.Value;
            changed = true;
        }

        if (!changed)
        {
            return;
        }

        user.UpdatedAt = clock.GetUtcNow();
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex)
            when (ex.InnerException
                    is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }
            )
        {
            throw new ConflictException(ErrorCodes.UsernameAlreadyTaken);
        }
    }

    public async Task UpdateSettingsAsync(
        UpdateUserSettingsRequest input,
        CancellationToken cancellationToken
    )
    {
        var user = currentUser.RequireUser();
        var changed = false;

        if (input.ReceiveAllAnnouncements.HasValue)
        {
            user.ReceiveAllAnnouncements = input.ReceiveAllAnnouncements.Value;
            changed = true;
        }

        if (input.ReceiveTelegramNotifications.HasValue)
        {
            user.ReceiveTelegramNotifications = false;
            changed = true;
        }

        if (input.ReceiveVkNotifications.HasValue)
        {
            user.ReceiveVkNotifications = false;
            changed = true;
        }

        if (!changed)
        {
            return;
        }

        user.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task EnableVkNotificationsAsync(CancellationToken ct)
    {
        var userId = currentUser.RequireId();
        var providerUserId = await db
            .SocialIdentities.AsNoTracking()
            .Where(s => s.UserId == userId && s.Provider == "vk")
            .Select(s => (long?)s.ProviderUserId)
            .SingleOrDefaultAsync(ct)
            ?? throw new NotFoundException(ErrorCodes.SocialAccountNotLinked);

        var allowed = await CheckMessengerAsync(
            $"vk_messages_check:{userId}",
            ErrorCodes.VkMessagesNotAllowed,
            () => vkClient.IsMessagesFromGroupAllowedAsync(providerUserId, ct),
            ct
        );
        if (!allowed)
        {
            throw new ConflictException(ErrorCodes.VkMessagesNotAllowed);
        }

        var now = clock.GetUtcNow();
        var updated = await db
            .Users.Where(u => u.Id == userId)
            .ExecuteUpdateAsync(
                s =>
                    s.SetProperty(u => u.ReceiveVkNotifications, valueExpression: true)
                        .SetProperty(u => u.UpdatedAt, now),
                ct
            );
        if (updated == 0)
        {
            throw new NotFoundException(ErrorCodes.UserNotFound);
        }

        LogMessengerEnabled(logger, userId, "vk");
    }

    public async Task EnableTelegramNotificationsAsync(CancellationToken ct)
    {
        var userId = currentUser.RequireId();
        var linked = await db
            .SocialIdentities.AsNoTracking()
            .AnyAsync(s => s.UserId == userId && s.Provider == "telegram", ct);
        if (!linked)
        {
            throw new NotFoundException(ErrorCodes.SocialAccountNotLinked);
        }

        await CheckMessengerAsync(
            $"telegram_messages_check:{userId}",
            ErrorCodes.TelegramBotBlocked,
            async () =>
            {
                await telegramSender.SendTelegramConfirmationAsync(userId, ct);
                return true;
            },
            ct
        );

        var now = clock.GetUtcNow();
        var updated = await db
            .Users.Where(u => u.Id == userId)
            .ExecuteUpdateAsync(
                s =>
                    s.SetProperty(u => u.ReceiveTelegramNotifications, valueExpression: true)
                        .SetProperty(u => u.UpdatedAt, now),
                ct
            );
        if (updated == 0)
        {
            throw new NotFoundException(ErrorCodes.UserNotFound);
        }

        LogMessengerEnabled(logger, userId, "telegram");
    }

    private async Task<bool> CheckMessengerAsync(
        string cooldownKey,
        string unavailableCode,
        Func<Task<bool>> check,
        CancellationToken ct
    )
    {
        var lease = await expiringState.ClaimCooldownAsync(
            cooldownKey,
            NotificationsCheckCooldownSeconds,
            ErrorCodes.NotificationsCheckTooFast,
            ct
        );

        try
        {
            return await check();
        }
        catch (NotificationRetryAfterException ex)
        {
            throw new RateLimitedException(
                ErrorCodes.NotificationsCheckTooFast,
                ex.RetryAfterSeconds
            );
        }
        catch (Exception ex)
            when (ex
                    is NotificationChannelUnavailableException
                        or UserNotReachableException
                        or UserRevokedChannelException
            )
        {
            throw new ConflictException(unavailableCode);
        }
        catch
        {
            await lease.ReleaseAsync(CancellationToken.None);
            throw;
        }
    }
}
