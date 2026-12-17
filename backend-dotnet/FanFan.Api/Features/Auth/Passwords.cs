using System.ComponentModel.DataAnnotations;
using System.Net.Mail;
using FanFan.Api.Common;
using FanFan.Api.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace FanFan.Api.Features.Auth;

public sealed record ChangePasswordInput([property: StringLength(128)] string? OldPassword,
    [property: Required, StringLength(128, MinimumLength = 10)] string NewPassword) : IInputModel;

public sealed class Passwords(PasswordHasher<Account> hasher, FanFanDbContext db, Sessions sessions, CurrentUserProvider currentUser)
{
    public static string Normalize(string? email)
    {
        var value = email?.Trim().ToLowerInvariant();
        if (value is not { Length: <= 254 } || !MailAddress.TryCreate(value, out var address) ||
            address.Address != value || !address.Host.Contains('.'))
        {
            throw new ConstraintViolationException("INVALID_EMAIL");
        }

        return value;
    }

    private bool Verify(Account account, string password)
    {
        if (account.PasswordHash is not { } hash)
        {
            return false;
        }

        if (hash.StartsWith("$argon2id$", StringComparison.Ordinal))
        {
            if (!Sodium.PasswordHash.ArgonHashStringVerify(hash, password))
            {
                return false;
            }
        }
        else
        {
            var result = hasher.VerifyHashedPassword(account, hash, password);
            if (result != PasswordVerificationResult.SuccessRehashNeeded)
            {
                return result == PasswordVerificationResult.Success;
            }
        }
        account.PasswordHash = hasher.HashPassword(account, password);
        return true;
    }

    public async Task<IResult> LoginAsync(HttpContext context)
    {
        if (!context.Request.HasFormContentType)
        {
            throw new InputValidationException([]);
        }

        var form = await context.Request.ReadFormAsync(context.RequestAborted);
        var email = Normalize(form["email"]);
        var password = form["password"].ToString();
        if (password.Length is 0 or > 128)
        {
            throw new InputValidationException([]);
        }

        var address = context.Connection.RemoteIpAddress?.ToString();
        await CountAttemptAsync("email:" + email, 5);
        if (address != null)
        {
            await CountAttemptAsync("ip:" + address, 20);
        }

        await using var tx = await db.Database.BeginTransactionAsync();
        var user = await db.Set<Account>()
            .FromSql($"SELECT *, xmin FROM \"Account\" WHERE \"Email\" = {email} FOR UPDATE")
            .SingleOrDefaultAsync();
        if (user?.PasswordHash == null)
        {
            _ = hasher.HashPassword(null!, password);
            throw new AuthenticationAppException("INVALID_CREDENTIALS");
        }
        if (!Verify(user, password))
        {
            throw new AuthenticationAppException("INVALID_CREDENTIALS");
        }

        await db.Database.ExecuteSqlAsync($"DELETE FROM login_attempt WHERE bucket IN ({"email:" + email}, {"ip:" + address})");
        await sessions.StartAsync(context, user);
        await tx.CommitAsync();
        return Results.NoContent();
    }

    private async Task CountAttemptAsync(string bucket, int limit)
    {
        // Each increment commits before verification, even if the password is rejected.
        var accepted = await db.Database.ExecuteSqlAsync($"""
            INSERT INTO login_attempt AS old (bucket, hits, expires)
            VALUES ({bucket}, 1, now() + interval '15 minutes')
            ON CONFLICT (bucket) DO UPDATE SET
                hits = CASE WHEN old.expires <= now() THEN 1 ELSE old.hits + 1 END,
                expires = CASE WHEN old.expires <= now() THEN excluded.expires ELSE old.expires END
            WHERE old.expires <= now() OR old.hits < {limit}
            """);
        if (accepted == 0)
        {
            throw new RateLimitedException("TOO_MANY_LOGIN_ATTEMPTS", 900);
        }
    }

    public async Task<IResult> ChangeAsync(HttpContext context)
    {
        var input = await InputModelBinder.BindAndValidateAsync<ChangePasswordInput>(context, context.RequestAborted);
        var user = currentUser.RequireUser();
        if (user.Email == null)
        {
            throw new ConflictException("USER_HAS_NO_EMAIL");
        }

        if (user.PasswordHash != null && (input.OldPassword == null || !Verify(user, input.OldPassword)))
        {
            throw new ConstraintViolationException("INCORRECT_PASSWORD");
        }

        await using var tx = await db.Database.BeginTransactionAsync();
        user.PasswordHash = hasher.HashPassword(user, input.NewPassword);
        await db.SaveChangesAsync();
        await sessions.RevokeOthersAsync(context.RequestAborted);
        await sessions.StartAsync(context, user);
        await tx.CommitAsync();
        return Results.NoContent();
    }

    public static async Task BootstrapAsync(IServiceProvider services, string username, string email, string role)
    {
        Names.Check(username);
        if (role is not ("organizer" or "volunteer" or "visitor" or "participant"))
        {
            throw new ArgumentException("Unknown role.", nameof(role));
        }

        if (!Console.IsInputRedirected)
        {
            throw new InvalidOperationException("Supply the password via standard input.");
        }

        var password = await Console.In.ReadLineAsync();
        if (password is not { Length: >= 10 and <= 128 })
        {
            throw new InputValidationException([]);
        }

        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        var user = new Account
        {
            Username = username,
            Email = Normalize(email),
            Role = role,
            Permissions = role == "organizer" ? [Permissions.Wildcard] : []
        };
        user.PasswordHash = scope.ServiceProvider.GetRequiredService<PasswordHasher<Account>>().HashPassword(user, password);
        db.Add(user);
        await db.SaveChangesAsync();
    }
}
