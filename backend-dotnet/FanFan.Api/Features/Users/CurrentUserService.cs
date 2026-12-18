using FanFan.Api.Common;
using FanFan.Api.Data;
using FanFan.Api.Features.Auth;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FanFan.Api.Features.Users;

public sealed class CurrentUserService(
    FanFanDbContext db,
    CurrentUserProvider currentUser,
    TimeProvider clock)
{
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
                user.ReceiveVkNotifications),
            identities);
    }

    public async Task<UsernameSuggestionDto> SuggestUsernameAsync(CancellationToken cancellationToken)
    {
        _ = currentUser.RequireId();
        var suggestion = await UsernameCatalog.SuggestAvailableAsync(db, cancellationToken);
        return new UsernameSuggestionDto(suggestion);
    }

    public async Task UpdateProfileAsync(UpdateCurrentUserInput input, CancellationToken cancellationToken)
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
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            throw new ConflictException(ErrorCodes.UsernameAlreadyTaken);
        }
    }

    public async Task UpdateSettingsAsync(UpdateUserSettingsInput input, CancellationToken cancellationToken)
    {
        var errors = new List<ValidationErrorDetail>();
        if (input.ReceiveTelegramNotifications.BoxedValue is true)
        {
            errors.Add(new ValidationErrorDetail(
                ["body", "receive_telegram_notifications"],
                "literal_error",
                new Dictionary<string, object> { ["expected"] = "False" }));
        }

        if (input.ReceiveVkNotifications.BoxedValue is true)
        {
            errors.Add(new ValidationErrorDetail(
                ["body", "receive_vk_notifications"],
                "literal_error",
                new Dictionary<string, object> { ["expected"] = "False" }));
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

    public async Task UnlinkSocialAccountAsync(SocialProvider provider, CancellationToken cancellationToken)
    {
        var userId = currentUser.RequireId();
        var providerWire = SocialProvidersCatalog.ToWireValue(provider);

        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
        var lockedUser = await db.Users
            .FromSql($"SELECT * FROM \"Users\" WHERE \"Id\" = {userId} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundException(ErrorCodes.UserNotFound);

        var identities = await db.SocialIdentities
            .Where(s => s.UserId == userId)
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

    public void EnableMessengerNotificationsStub(SocialProvider provider)
    {
        var user = currentUser.RequireUser();
        var providerWire = SocialProvidersCatalog.ToWireValue(provider);
        if (!user.SocialIdentities.Any(s => s.Provider == providerWire))
        {
            throw new NotFoundException(ErrorCodes.SocialAccountNotLinked);
        }

        // Batch 7 replaces this stub with live Telegram Bot API / VK Community Messages verification.
        throw new ConflictException(
            provider == SocialProvider.Vk
                ? ErrorCodes.VkMessagesNotAllowed
                : ErrorCodes.TelegramBotBlocked);
    }
}
