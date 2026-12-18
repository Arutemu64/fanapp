using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using FanFan.Api.Common;
using FanFan.Api.Configuration;
using FanFan.Api.Data;
using FanFan.Api.Features.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace FanFan.Api.Features.Auth;

public sealed class EmailCodeService(
    FanFanDbContext db,
    IServiceScopeFactory scopes,
    TimeProvider clock,
    SessionService sessions,
    CurrentUserProvider currentUser,
    CaptchaService captcha,
    ICodeDelivery delivery,
    ExpiringStateStore stateStore,
    IOptions<FanFanOptions> options
)
{
    private const string PurposeLogin = "email_login";
    private const string PurposeConfirmation = "email_confirmation";
    private const int RequestIpMaxAttempts = 20;
    private const int RequestIpWindowSeconds = 600;
    private const int RequestCooldownSeconds = 60;
    private const int LoginCodeTtlSeconds = 15 * 60;
    private const int ConfirmationCodeTtlSeconds = 60 * 60;
    private const int OtpMaxAttempts = 5;
    private const int OtpAttemptWindowSeconds = 15 * 60;

    private readonly byte[] _hmacSecret = Encoding.UTF8.GetBytes(
        string.IsNullOrWhiteSpace(options.Value.Web.SecretKey)
            ? "fanfan-dotnet-dev-otp-hmac-key"
            : options.Value.Web.SecretKey
    );

    public async Task RequestLoginCodeAsync(
        HttpContext context,
        RequestLoginCodeBody input,
        CancellationToken cancellationToken
    )
    {
        var clientIp = ClientIpResolver.GetClientIp(context);
        if (!string.IsNullOrEmpty(clientIp))
        {
            await stateStore.HitRateLimitAsync(
                $"login_code:ip:{clientIp}",
                RequestIpMaxAttempts,
                RequestIpWindowSeconds,
                ErrorCodes.TooManyLoginCodeRequests,
                cancellationToken
            );
        }

        await captcha.VerifyAsync(input.CaptchaToken, cancellationToken);

        var email = EmailNormalizer.NormalizeOrThrowDomain(input.Email);
        var lease = await stateStore.ClaimCooldownAsync(
            $"email_code_request:{email}",
            RequestCooldownSeconds,
            ErrorCodes.EmailCodeRequestTooFast,
            cancellationToken
        );

        try
        {
            var user = await GetOrCreateVisitorByEmailAsync(email, cancellationToken);
            var code = GenerateSixDigitCode();
            await IssueCodeAsync(
                PurposeLogin,
                email,
                code,
                user.Id.ToString(),
                LoginCodeTtlSeconds,
                cancellationToken
            );
            await delivery.SendAsync(
                email,
                user.Username,
                code,
                confirmation: false,
                cancellationToken
            );
        }
        catch
        {
            await lease.ReleaseAsync(CancellationToken.None);
            throw;
        }
    }

    public async Task LoginWithCodeAsync(
        HttpContext context,
        LoginWithCodeInput input,
        CancellationToken cancellationToken
    )
    {
        var email = EmailNormalizer.NormalizeOrThrowDomain(input.Email);
        var matchedValue = await ConsumeCodeAsync(
            PurposeLogin,
            email,
            input.Code,
            cancellationToken
        );
        if (!Guid.TryParse(matchedValue, out var userId))
        {
            throw new ConstraintViolationException(ErrorCodes.InvalidOtpCode);
        }

        // Keep the address valid until session issuance commits, even during an email change.
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
        var user = await db
            .Users.FromSql($"SELECT * FROM \"Users\" WHERE \"Id\" = {userId} FOR UPDATE")
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);
        if (user?.Email != email)
        {
            throw new ConstraintViolationException(ErrorCodes.InvalidOtpCode);
        }

        var token = await sessions.SaveSessionAsync(user.Id, cancellationToken);
        await tx.CommitAsync(cancellationToken);
        sessions.SetSessionCookie(context, token);
    }

    public async Task RequestEmailChangeAsync(
        HttpContext context,
        ChangeEmailInput input,
        CancellationToken cancellationToken
    )
    {
        var clientIp = ClientIpResolver.GetClientIp(context);
        if (!string.IsNullOrEmpty(clientIp))
        {
            await stateStore.HitRateLimitAsync(
                $"email_change:ip:{clientIp}",
                RequestIpMaxAttempts,
                RequestIpWindowSeconds,
                ErrorCodes.TooManyLoginCodeRequests,
                cancellationToken
            );
        }

        var newEmail = EmailNormalizer.NormalizeOrThrowDomain(input.NewEmail);
        var actor = currentUser.RequireUser();
        if (string.Equals(actor.Email, newEmail, StringComparison.Ordinal))
        {
            return;
        }

        var emailTaken = await db
            .Users.AsNoTracking()
            .AnyAsync(u => u.Email == newEmail && u.Id != actor.Id, cancellationToken);
        if (emailTaken)
        {
            throw new ConflictException(ErrorCodes.EmailAlreadyExists);
        }

        var lease = await stateStore.ClaimCooldownAsync(
            $"email_code_request:{newEmail}",
            RequestCooldownSeconds,
            ErrorCodes.EmailCodeRequestTooFast,
            cancellationToken
        );

        try
        {
            var code = GenerateSixDigitCode();
            await IssueCodeAsync(
                PurposeConfirmation,
                actor.Id.ToString(),
                code,
                newEmail,
                ConfirmationCodeTtlSeconds,
                cancellationToken
            );
            await delivery.SendAsync(
                newEmail,
                actor.Username,
                code,
                confirmation: true,
                cancellationToken
            );
        }
        catch
        {
            await lease.ReleaseAsync(CancellationToken.None);
            throw;
        }
    }

    public async Task ConfirmEmailCodeAsync(
        ConfirmEmailCodeInput input,
        CancellationToken cancellationToken
    )
    {
        var userId = currentUser.RequireId();
        var targetEmailValue = await ConsumeCodeAsync(
            PurposeConfirmation,
            userId.ToString(),
            input.Code,
            cancellationToken
        );
        if (targetEmailValue is null)
        {
            throw new ConstraintViolationException(ErrorCodes.InvalidOtpCode);
        }

        var targetEmail = EmailNormalizer.NormalizeOrThrowDomain(targetEmailValue);

        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
        var lockedUser = await db
            .Users.FromSql($"SELECT * FROM \"Users\" WHERE \"Id\" = {userId} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundException(ErrorCodes.UserNotFound);

        var takenByOther = await db
            .Users.AsNoTracking()
            .AnyAsync(u => u.Email == targetEmail && u.Id != userId, cancellationToken);
        if (takenByOther)
        {
            throw new ConstraintViolationException(ErrorCodes.InvalidOtpCode);
        }

        lockedUser.Email = targetEmail;
        lockedUser.UpdatedAt = clock.GetUtcNow();
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            await tx.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException ex)
            when (ex.InnerException
                    is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }
            )
        {
            throw new ConstraintViolationException(ErrorCodes.InvalidOtpCode);
        }
    }

    private async Task<UserEntity> GetOrCreateVisitorByEmailAsync(
        string email,
        CancellationToken cancellationToken
    )
    {
        var existing = await db
            .Users.AsNoTracking()
            .SingleOrDefaultAsync(u => u.Email == email, cancellationToken);
        if (existing is not null)
        {
            return existing;
        }

        for (var attempt = 0; attempt < 3; attempt++)
        {
            await using var scope = scopes.CreateAsyncScope();
            var createDb = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
            var candidate = new UserEntity
            {
                Username = await UsernameCatalog.SuggestAvailableAsync(createDb, cancellationToken),
                Email = email,
                Role = UserRoles.ToWireValue(UserRole.Visitor),
            };

            try
            {
                await UsernameCatalog.InsertWithUniqueNumberAsync(
                    createDb,
                    candidate,
                    clock,
                    cancellationToken
                );
                return candidate;
            }
            catch (ConflictException ex) when (ex.Code == ErrorCodes.EmailAlreadyExists)
            {
                var raced = await createDb
                    .Users.AsNoTracking()
                    .SingleOrDefaultAsync(u => u.Email == email, cancellationToken);
                if (raced is not null)
                {
                    return raced;
                }
            }
            catch (ConflictException ex) when (ex.Code == ErrorCodes.UsernameAlreadyTaken)
            {
                // Retry with another random username candidate.
            }
        }

        throw new InvalidOperationException("Could not provision user account for login code.");
    }

    private async Task IssueCodeAsync(
        string purpose,
        string subject,
        string code,
        string value,
        int ttlSeconds,
        CancellationToken cancellationToken
    )
    {
        var codeHash = HashCode(purpose, subject, code);
        var expiresAt = clock.GetUtcNow().AddSeconds(ttlSeconds);
        var now = clock.GetUtcNow();

        await using var scope = scopes.CreateAsyncScope();
        var codeDb = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        await codeDb.Database.OpenConnectionAsync(cancellationToken);

        await using var cmd = codeDb.Database.GetDbConnection().CreateCommand();
        cmd.CommandText = """
            INSERT INTO "AuthCodes" ("Purpose", "Subject", "CodeHash", "Value", "ExpiresAt", "CreatedAt")
            VALUES (@purpose, @subject, @codeHash, @value, @expiresAt, @createdAt)
            ON CONFLICT ("Purpose", "Subject") DO UPDATE SET
                "CodeHash" = EXCLUDED."CodeHash",
                "Value" = EXCLUDED."Value",
                "ExpiresAt" = EXCLUDED."ExpiresAt"
            """;
        AddParameter(cmd, "purpose", purpose);
        AddParameter(cmd, "subject", subject);
        AddParameter(cmd, "codeHash", codeHash);
        AddParameter(cmd, "value", value);
        AddParameter(cmd, "expiresAt", expiresAt);
        AddParameter(cmd, "createdAt", now);

        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task<string?> ConsumeCodeAsync(
        string purpose,
        string subject,
        string code,
        CancellationToken cancellationToken
    )
    {
        var attemptsKey = $"{purpose}:attempts:{subject}";
        await stateStore.HitRateLimitAsync(
            attemptsKey,
            OtpMaxAttempts,
            OtpAttemptWindowSeconds,
            ErrorCodes.TooManyOtpAttempts,
            cancellationToken
        );

        var codeHash = HashCode(purpose, subject, code);
        await using var scope = scopes.CreateAsyncScope();
        var codeDb = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        await codeDb.Database.OpenConnectionAsync(cancellationToken);

        await using var cmd = codeDb.Database.GetDbConnection().CreateCommand();
        cmd.CommandText = """
            DELETE FROM "AuthCodes"
            WHERE "Purpose" = @purpose
                AND "Subject" = @subject
                AND "CodeHash" = @codeHash
                AND "ExpiresAt" > now()
            RETURNING "Value"
            """;
        AddParameter(cmd, "purpose", purpose);
        AddParameter(cmd, "subject", subject);
        AddParameter(cmd, "codeHash", codeHash);

        var raw = await cmd.ExecuteScalarAsync(cancellationToken);
        if (raw is string matched)
        {
            await stateStore.ResetRateLimitAsync(attemptsKey, cancellationToken);
            return matched;
        }

        return null;
    }

    private string HashCode(string purpose, string subject, string code)
    {
        var payload = Encoding.UTF8.GetBytes($"{purpose}:{subject}:{code}");
        return Convert.ToHexStringLower(HMACSHA256.HashData(_hmacSecret, payload));
    }

    private static string GenerateSixDigitCode() =>
        RandomNumberGenerator.GetInt32(1_000_000).ToString("D6", CultureInfo.InvariantCulture);

    private static void AddParameter(DbCommand command, string name, object value)
    {
        command.Parameters.Add(new NpgsqlParameter(name, value));
    }
}
