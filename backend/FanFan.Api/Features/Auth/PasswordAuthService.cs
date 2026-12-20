using FanFan.Api.Common;
using FanFan.Api.Common.Identity;
using FanFan.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace FanFan.Api.Features.Auth;

public sealed class PasswordAuthService(
    Argon2idHasher hasher,
    FanFanDbContext db,
    SessionService sessions,
    CurrentUserProvider currentUser,
    ExpiringStateStore stateStore,
    TimeProvider clock
)
{
    private const int AccountAttemptLimit = 5;
    private const int IpAttemptLimit = 20;
    private const int AttemptWindowSeconds = 900;

    public async Task<string> LoginAsync(
        string email,
        string password,
        string? clientIp,
        CancellationToken cancellationToken
    )
    {
        var emailBucket = $"login:email:{email}";
        await stateStore.HitRateLimitAsync(
            emailBucket,
            AccountAttemptLimit,
            AttemptWindowSeconds,
            ErrorCodes.TooManyLoginAttempts,
            cancellationToken
        );

        if (!string.IsNullOrEmpty(clientIp))
        {
            var ipBucket = $"login:ip:{clientIp}";
            await stateStore.HitRateLimitAsync(
                ipBucket,
                IpAttemptLimit,
                AttemptWindowSeconds,
                ErrorCodes.TooManyLoginAttempts,
                cancellationToken
            );
        }

        var user = await db
            .Users.AsNoTracking()
            .SingleOrDefaultAsync(u => u.Email == email, cancellationToken);

        if (user?.HashedPassword is null)
        {
            _ = await hasher.HashAsync(password, cancellationToken);
            throw new AuthenticationAppException(ErrorCodes.InvalidCredentials);
        }

        if (!await hasher.VerifyAsync(user.HashedPassword, password, cancellationToken))
        {
            throw new AuthenticationAppException(ErrorCodes.InvalidCredentials);
        }

        // Recheck after hashing so we only hold the row lock during session issuance.
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
        var locked = await db
            .Users.FromSql($"SELECT * FROM \"Users\" WHERE \"Id\" = {user.Id} FOR UPDATE")
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);
        if (locked?.Email != email || locked.HashedPassword != user.HashedPassword)
        {
            throw new AuthenticationAppException(ErrorCodes.InvalidCredentials);
        }

        var token = await sessions.SaveSessionAsync(user.Id, cancellationToken);
        await db.RateLimits.Where(r => r.Key == emailBucket).ExecuteDeleteAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);
        return token;
    }

    public async Task<string> ChangePasswordAsync(
        ChangePasswordRequest input,
        CancellationToken cancellationToken
    )
    {
        var userId = currentUser.RequireId();
        var bucket = $"password-change:{userId}";
        await stateStore.HitRateLimitAsync(
            bucket,
            AccountAttemptLimit,
            AttemptWindowSeconds,
            ErrorCodes.TooManyLoginAttempts,
            cancellationToken
        );

        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
        var user = await db
            .Users.FromSql($"SELECT * FROM \"Users\" WHERE \"Id\" = {userId} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundException(ErrorCodes.UserNotFound);

        // Authentication already tracked this user before the row lock was acquired.
        await db.Entry(user).ReloadAsync(cancellationToken);
        if (user.Email is null)
        {
            throw new ConstraintViolationException(ErrorCodes.UserHasNoEmail);
        }
        if (user.HashedPassword is null)
        {
            currentUser.RequireRecentSession();
        }
        else if (input.OldPassword is not null || !currentUser.CanRecoverPassword)
        {
            if (
                string.IsNullOrEmpty(input.OldPassword)
                || !await hasher.VerifyAsync(
                    user.HashedPassword,
                    input.OldPassword,
                    cancellationToken
                )
            )
            {
                throw new ConstraintViolationException(ErrorCodes.IncorrectPassword);
            }
        }

        if (!PasswordPolicy.IsAllowed(input.NewPassword, user.Email, user.Username))
        {
            throw new ConstraintViolationException(ErrorCodes.WeakPassword);
        }

        user.HashedPassword = await hasher.HashAsync(input.NewPassword, cancellationToken);
        user.UpdatedAt = clock.GetUtcNow();
        var token = await sessions.RotateAsync(cancellationToken);
        await db.RateLimits.Where(r => r.Key == bucket).ExecuteDeleteAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);
        return token;
    }
}
