using FanFan.Api.Common;
using FanFan.Api.Common.Identity;
using FanFan.Api.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FanFan.Api.Features.Users;

public sealed class SocialAccountService(
    UserRegistrationService registration,
    CurrentUserProvider currentUser,
    FanFanDbContext db,
    TimeProvider clock
)
{
    public async Task<string?> FinishLinkAsync(
        VerifiedSocialIdentity verified,
        Guid initiatorId,
        CancellationToken cancellationToken
    )
    {
        if (currentUser.Id != initiatorId)
        {
            return "session_changed";
        }

        var providerWire = SocialProvidersCatalog.ToWireValue(verified.Provider);
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);

        _ = await db
            .Users.FromSql($"SELECT * FROM \"Users\" WHERE \"Id\" = {initiatorId} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken);

        var existingBySubject = await db.SocialIdentities.SingleOrDefaultAsync(
            s => s.Provider == providerWire && s.Subject == verified.Subject,
            cancellationToken
        );

        if (existingBySubject is not null)
        {
            if (existingBySubject.UserId != initiatorId)
            {
                return "linked_to_another_account";
            }

            if (existingBySubject.ProviderUserId != verified.ProviderUserId)
            {
                existingBySubject.ProviderUserId = verified.ProviderUserId;
                existingBySubject.UpdatedAt = clock.GetUtcNow();
                await db.SaveChangesAsync(cancellationToken);
            }

            await tx.CommitAsync(cancellationToken);
            return null;
        }

        var alreadyHasProvider = await db.SocialIdentities.AnyAsync(
            s => s.UserId == initiatorId && s.Provider == providerWire,
            cancellationToken
        );
        if (alreadyHasProvider)
        {
            return "user_already_has_provider";
        }

        var now = clock.GetUtcNow();
        db.SocialIdentities.Add(
            new SocialIdentityEntity
            {
                UserId = initiatorId,
                Provider = providerWire,
                Subject = verified.Subject,
                ProviderUserId = verified.ProviderUserId,
                CreatedAt = now,
                UpdatedAt = now,
            }
        );

        try
        {
            await db.SaveChangesAsync(cancellationToken);
            await tx.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException ex)
            when (ex.InnerException
                    is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg
            )
        {
            if (pg.ConstraintName?.Contains("UserId", StringComparison.OrdinalIgnoreCase) == true)
            {
                return "user_already_has_provider";
            }

            return "linked_to_another_account";
        }

        return null;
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

    public async Task<Guid> ResolveLoginAsync(
        VerifiedSocialIdentity verified,
        CancellationToken cancellationToken
    )
    {
        var providerWire = SocialProvidersCatalog.ToWireValue(verified.Provider);
        var existingIdentity = await db.SocialIdentities.SingleOrDefaultAsync(
            s => s.Provider == providerWire && s.Subject == verified.Subject,
            cancellationToken
        );

        Guid userId;
        if (existingIdentity is not null)
        {
            if (existingIdentity.ProviderUserId != verified.ProviderUserId)
            {
                existingIdentity.ProviderUserId = verified.ProviderUserId;
                existingIdentity.UpdatedAt = clock.GetUtcNow();
                await db.SaveChangesAsync(cancellationToken);
            }

            userId = existingIdentity.UserId;
        }
        else
        {
            await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
            var now = clock.GetUtcNow();
            var user = await registration.CreateSocialVisitorAsync(cancellationToken);
            db.SocialIdentities.Add(
                new SocialIdentityEntity
                {
                    UserId = user.Id,
                    Provider = providerWire,
                    Subject = verified.Subject,
                    ProviderUserId = verified.ProviderUserId,
                    CreatedAt = now,
                    UpdatedAt = now,
                }
            );
            await db.SaveChangesAsync(cancellationToken);
            await tx.CommitAsync(cancellationToken);
            userId = user.Id;
        }

        return userId;
    }
}
