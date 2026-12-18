using FanFan.Api.Common;
using FanFan.Api.Data;
using FanFan.Api.Features.Auth;
using FanFan.Api.Features.Notifications;
using FanFan.Api.Integrations.Messaging;
using FanFan.Api.Integrations.Vk;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FanFan.Api.Features.Users;

public sealed partial class CurrentUserService(
    FanFanDbContext db,
    CurrentUserProvider currentUser,
    ExpiringStateStore expiringState,
    IVkCommunityClient vkClient,
    ChannelSender channelSender,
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

    public CurrentUserDto GetCurrentUser()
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

        var identities = new List<UserSocialIdentityDto>(user.SocialIdentities.Count);
        foreach (var social in user.SocialIdentities)
        {
            if (SocialProvidersCatalog.TryParse(social.Provider, out var parsedProvider))
            {
                identities.Add(new UserSocialIdentityDto(parsedProvider));
            }
        }

        UserTicketDto? ticket = null;
        if (user.Ticket is not null)
        {
            if (!UserRoles.TryParse(user.Ticket.Role, out var parsedTicketRole))
            {
                parsedTicketRole = UserRole.Visitor;
            }

            ticket = new UserTicketDto(user.Ticket.Id, user.Ticket.Barcode, parsedTicketRole);
        }

        return new CurrentUserDto(
            user.Id,
            user.Username,
            parsedRole,
            user.Number,
            user.Email,
            user.AvatarSeed,
            user.HashedPassword is not null,
            ticket,
            permissions,
            new UserSettingsDto(
                user.ReceiveAllAnnouncements,
                user.ReceiveTelegramNotifications,
                user.ReceiveVkNotifications
            ),
            identities
        );
    }

    public async Task<UsernameSuggestionDto> SuggestUsernameAsync(
        CancellationToken cancellationToken
    )
    {
        _ = currentUser.RequireId();
        var suggestion = await UsernameCatalog.SuggestAvailableAsync(db, cancellationToken);
        return new UsernameSuggestionDto(suggestion);
    }

    public async Task UpdateProfileAsync(
        UpdateCurrentUserInput input,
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
        UpdateUserSettingsInput input,
        CancellationToken cancellationToken
    )
    {
        var errors = new List<ValidationErrorDetail>();
        if (input.ReceiveTelegramNotifications.BoxedValue is true)
        {
            errors.Add(
                new ValidationErrorDetail(
                    ["body", "receive_telegram_notifications"],
                    "literal_error",
                    new Dictionary<string, object>(StringComparer.Ordinal)
                    {
                        ["expected"] = "False",
                    }
                )
            );
        }

        if (input.ReceiveVkNotifications.BoxedValue is true)
        {
            errors.Add(
                new ValidationErrorDetail(
                    ["body", "receive_vk_notifications"],
                    "literal_error",
                    new Dictionary<string, object>(StringComparer.Ordinal)
                    {
                        ["expected"] = "False",
                    }
                )
            );
        }

        if (errors.Count > 0)
        {
            throw new InputValidationException(errors);
        }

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

    public async Task UnlinkSocialAccountAsync(
        SocialProvider provider,
        CancellationToken cancellationToken
    )
    {
        var userId = currentUser.RequireId();
        var providerWire = SocialProvidersCatalog.ToWireValue(provider);

        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
        var lockedUser = await db
            .Users.FromSql($"SELECT * FROM \"Users\" WHERE \"Id\" = {userId} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundException(ErrorCodes.UserNotFound);

        var identities = await db
            .SocialIdentities.Where(s => s.UserId == userId)
            .ToListAsync(cancellationToken);

        var target = identities.SingleOrDefault(s => s.Provider == providerWire);
        if (target is null)
        {
            return;
        }

        if (lockedUser.Email is null && identities.Count <= 1)
        {
            throw new ConflictException(ErrorCodes.CannotRemoveLastSignInMethod);
        }

        db.SocialIdentities.Remove(target);
        await db.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);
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

        var lease = await expiringState.ClaimCooldownAsync(
            $"vk_messages_check:{userId}",
            NotificationsCheckCooldownSeconds,
            ErrorCodes.NotificationsCheckTooFast,
            ct
        );

        bool allowed;
        try
        {
            allowed = await vkClient.IsMessagesFromGroupAllowedAsync(providerUserId, ct);
        }
        catch (NotificationRetryAfterException ex)
        {
            throw new RateLimitedException(
                ErrorCodes.NotificationsCheckTooFast,
                ex.RetryAfterSeconds
            );
        }
        catch (NotificationChannelUnavailableException)
        {
            throw new ConflictException(ErrorCodes.VkMessagesNotAllowed);
        }
        catch (UserNotReachableException)
        {
            throw new ConflictException(ErrorCodes.VkMessagesNotAllowed);
        }
        catch (UserRevokedChannelException)
        {
            throw new ConflictException(ErrorCodes.VkMessagesNotAllowed);
        }
        catch
        {
            await lease.ReleaseAsync(CancellationToken.None);
            throw;
        }

        if (!allowed)
        {
            throw new ConflictException(ErrorCodes.VkMessagesNotAllowed);
        }

        var now = clock.GetUtcNow();
        var updated = await db
            .Users.Where(u => u.Id == userId)
            .ExecuteUpdateAsync(
                s =>
                    s.SetProperty(u => u.ReceiveVkNotifications, true)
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

        var lease = await expiringState.ClaimCooldownAsync(
            $"telegram_messages_check:{userId}",
            NotificationsCheckCooldownSeconds,
            ErrorCodes.NotificationsCheckTooFast,
            ct
        );

        try
        {
            await channelSender.SendTelegramConfirmationAsync(userId, ct);
        }
        catch (NotificationRetryAfterException ex)
        {
            throw new RateLimitedException(
                ErrorCodes.NotificationsCheckTooFast,
                ex.RetryAfterSeconds
            );
        }
        catch (NotificationChannelUnavailableException)
        {
            throw new ConflictException(ErrorCodes.TelegramBotBlocked);
        }
        catch (UserNotReachableException)
        {
            throw new ConflictException(ErrorCodes.TelegramBotBlocked);
        }
        catch (UserRevokedChannelException)
        {
            throw new ConflictException(ErrorCodes.TelegramBotBlocked);
        }
        catch
        {
            await lease.ReleaseAsync(CancellationToken.None);
            throw;
        }

        var now = clock.GetUtcNow();
        var updated = await db
            .Users.Where(u => u.Id == userId)
            .ExecuteUpdateAsync(
                s =>
                    s.SetProperty(u => u.ReceiveTelegramNotifications, true)
                        .SetProperty(u => u.UpdatedAt, now),
                ct
            );
        if (updated == 0)
        {
            throw new NotFoundException(ErrorCodes.UserNotFound);
        }

        LogMessengerEnabled(logger, userId, "telegram");
    }
}
