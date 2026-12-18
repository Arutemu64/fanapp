using FanFan.Api.Common;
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
    private const int MaxPasswordLength = 128;
    private const int AccountAttemptLimit = 5;
    private const int IpAttemptLimit = 20;
    private const int AttemptWindowSeconds = 900;

    public async Task LoginAsync(HttpContext context, CancellationToken cancellationToken)
    {
        if (!context.Request.HasFormContentType)
        {
            throw new BadHttpRequestException(
                "Expected application/x-www-form-urlencoded.",
                StatusCodes.Status415UnsupportedMediaType
            );
        }

        var form = await context.Request.ReadFormAsync(cancellationToken);
        var (email, password) = ValidateLoginForm(form);

        var clientIp = ClientIpResolver.GetClientIp(context);
        var emailBucket = $"login:email:{email}";
        await stateStore.HitRateLimitAsync(
            emailBucket,
            AccountAttemptLimit,
            AttemptWindowSeconds,
            ErrorCodes.TooManyLoginAttempts,
            cancellationToken
        );

        string? ipBucket = null;
        if (!string.IsNullOrEmpty(clientIp))
        {
            ipBucket = $"login:ip:{clientIp}";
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
        await db
            .RateLimits.Where(r => r.Key == emailBucket || r.Key == ipBucket)
            .ExecuteDeleteAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);
        sessions.SetSessionCookie(context, token);
    }

    public async Task ChangePasswordAsync(
        HttpContext context,
        ChangePasswordInput input,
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
        if (user.HashedPassword is not null)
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

        user.HashedPassword = await hasher.HashAsync(input.NewPassword, cancellationToken);
        user.UpdatedAt = clock.GetUtcNow();
        await sessions.RevokeUserSessionsAsync(user.Id, cancellationToken);
        var token = await sessions.SaveSessionAsync(user.Id, cancellationToken);
        await db.RateLimits.Where(r => r.Key == bucket).ExecuteDeleteAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);
        sessions.SetSessionCookie(context, token);
    }

    private static (string Email, string Password) ValidateLoginForm(IFormCollection form)
    {
        var errors = new List<ValidationErrorDetail>();
        foreach (var key in form.Keys)
        {
            if (key is not ("email" or "password"))
            {
                errors.Add(
                    new ValidationErrorDetail(
                        ["body", key],
                        "extra_forbidden",
                        new Dictionary<string, object>(StringComparer.Ordinal)
                    )
                );
            }
        }

        var hasEmail = form.TryGetValue("email", out var emailValues);
        var hasPassword = form.TryGetValue("password", out var passwordValues);
        var rawEmail = hasEmail ? emailValues.ToString() : null;
        var rawPassword = hasPassword ? passwordValues.ToString() : null;

        var normalizedEmail = string.Empty;
        if (!hasEmail || string.IsNullOrEmpty(rawEmail))
        {
            errors.Add(
                new ValidationErrorDetail(
                    ["body", "email"],
                    "missing",
                    new Dictionary<string, object>(StringComparer.Ordinal)
                )
            );
        }
        else if (!EmailNormalizer.TryNormalize(rawEmail, out normalizedEmail))
        {
            errors.Add(
                new ValidationErrorDetail(
                    ["body", "email"],
                    "value_error",
                    new Dictionary<string, object>(StringComparer.Ordinal)
                )
            );
        }

        if (!hasPassword || string.IsNullOrEmpty(rawPassword))
        {
            errors.Add(
                new ValidationErrorDetail(
                    ["body", "password"],
                    "missing",
                    new Dictionary<string, object>(StringComparer.Ordinal)
                )
            );
        }
        else if (rawPassword.Length > MaxPasswordLength)
        {
            errors.Add(
                new ValidationErrorDetail(
                    ["body", "password"],
                    "string_too_long",
                    new Dictionary<string, object>(StringComparer.Ordinal)
                    {
                        ["max_length"] = MaxPasswordLength,
                    }
                )
            );
        }

        if (errors.Count > 0)
        {
            throw new InputValidationException(errors);
        }

        return (normalizedEmail, rawPassword!);
    }
}
