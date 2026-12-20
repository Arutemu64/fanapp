using System.Data.Common;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using FanFan.Api.Common;
using FanFan.Api.Common.Identity;
using FanFan.Api.Configuration;
using FanFan.Api.Data;
using FanFan.Api.Features.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Options;
using Npgsql;

namespace FanFan.Api.Features.Auth;

public sealed class EmailCodeService(
    FanFanDbContext db,
    IServiceScopeFactory scopes,
    TimeProvider clock,
    UserRegistrationService registration,
    SessionService sessions,
    CurrentUserProvider currentUser,
    CaptchaService captcha,
    ICodeDelivery delivery,
    ExpiringStateStore stateStore,
    IOptions<FanFanOptions> options
)
{
    private const string PendingRegistration = "new";
    private const string PurposeLogin = "email_login";
    private const string PurposeConfirmation = "email_confirmation";
    private const int RequestIpMaxAttempts = 20;
    private const int RequestIpWindowSeconds = 600;
    private const int RequestCooldownSeconds = 60;
    internal const int CodeLifetimeMinutes = 15;
    private const int OtpMaxAttempts = 5;
    private const int OtpAttemptWindowSeconds = 15 * 60;

    private readonly byte[] _hmacSecret = Encoding.UTF8.GetBytes(
        string.IsNullOrWhiteSpace(options.Value.Web.SecretKey)
            ? "fanfan-dotnet-dev-otp-hmac-key"
            : options.Value.Web.SecretKey
    );

    public async Task RequestLoginCodeAsync(
        string? clientIp,
        LoginCodeRequest input,
        CancellationToken cancellationToken
    )
    {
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
            var user = await db
                .Users.AsNoTracking()
                .Where(u => u.Email == email)
                .Select(u => new { u.Id, u.Username })
                .SingleOrDefaultAsync(cancellationToken);
            var code = GenerateSixDigitCode();
            await IssueCodeAsync(
                PurposeLogin,
                email,
                code,
                user?.Id.ToString() ?? PendingRegistration,
                CodeLifetimeMinutes * 60,
                cancellationToken
            );
            await delivery.SendAsync(
                email,
                user?.Username,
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

    public async Task<string> LoginWithCodeAsync(
        LoginWithCodeRequest input,
        CancellationToken cancellationToken
    )
    {
        var email = EmailNormalizer.NormalizeOrThrowDomain(input.Email);
        await CountAttemptAsync(PurposeLogin, email, cancellationToken);
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
        // Use the same lock order as credential changes, which also invalidate unused codes.
        var user = await db
            .Users.FromSql($"SELECT * FROM \"Users\" WHERE \"Email\" = {email} FOR UPDATE")
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);
        var matchedValue = await ConsumeCodeAsync(
            PurposeLogin,
            email,
            input.Code,
            cancellationToken
        );
        if (matchedValue == PendingRegistration && user is null)
        {
            try
            {
                user = await registration.CreateVisitorAsync(email, cancellationToken);
            }
            catch (ConflictException ex) when (ex.Code == ErrorCodes.EmailAlreadyExists)
            {
                // Never use a registration code to sign in to a subsequently linked account.
                throw new ConstraintViolationException(ErrorCodes.InvalidOtpCode);
            }
        }
        else if (user is null || matchedValue != user.Id.ToString())
        {
            throw new ConstraintViolationException(ErrorCodes.InvalidOtpCode);
        }

        var token = await sessions.SaveSessionAsync(
            user.Id,
            cancellationToken,
            verifiedEmail: true
        );
        await tx.CommitAsync(cancellationToken);
        return token;
    }

    public async Task RequestEmailChangeAsync(
        string? clientIp,
        ChangeEmailRequest input,
        CancellationToken cancellationToken
    )
    {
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

        var sessionHash = currentUser.RequireRecentSession();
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
                sessionHash,
                code,
                newEmail,
                CodeLifetimeMinutes * 60,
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

    public async Task<string> ConfirmEmailCodeAsync(
        ConfirmEmailCodeRequest input,
        CancellationToken cancellationToken
    )
    {
        var userId = currentUser.RequireId();
        var session = currentUser.RequireRecentSession();
        await CountAttemptAsync(PurposeConfirmation, session, cancellationToken);
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
        var lockedUser = await db
            .Users.FromSql($"SELECT * FROM \"Users\" WHERE \"Id\" = {userId} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundException(ErrorCodes.UserNotFound);

        var targetEmail = await ConsumeCodeAsync(
            PurposeConfirmation,
            session,
            input.Code,
            cancellationToken
        );
        currentUser.RequireRecentSession();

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
            var token = await sessions.RotateAsync(cancellationToken);
            await tx.CommitAsync(cancellationToken);
            return token;
        }
        catch (DbUpdateException ex)
            when (ex.InnerException
                    is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation }
            )
        {
            throw new ConstraintViolationException(ErrorCodes.InvalidOtpCode);
        }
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

    private static string AttemptsKey(string purpose, string subject) =>
        $"{purpose}:attempts:{subject}";

    private Task CountAttemptAsync(string purpose, string subject, CancellationToken ct) =>
        stateStore.HitRateLimitAsync(
            AttemptsKey(purpose, subject),
            OtpMaxAttempts,
            OtpAttemptWindowSeconds,
            ErrorCodes.TooManyOtpAttempts,
            ct
        );

    private async Task<string> ConsumeCodeAsync(
        string purpose,
        string subject,
        string code,
        CancellationToken cancellationToken
    )
    {
        var codeHash = HashCode(purpose, subject, code);
        await using var cmd = db.Database.GetDbConnection().CreateCommand();
        cmd.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
        cmd.CommandText = """
            DELETE FROM "AuthCodes"
            WHERE "Purpose" = @purpose
                AND "Subject" = @subject
                AND "CodeHash" = @codeHash
                AND "ExpiresAt" > statement_timestamp()
            RETURNING "Value"
            """;
        AddParameter(cmd, "purpose", purpose);
        AddParameter(cmd, "subject", subject);
        AddParameter(cmd, "codeHash", codeHash);

        var raw = await cmd.ExecuteScalarAsync(cancellationToken);
        if (raw is not string matched)
        {
            throw new ConstraintViolationException(ErrorCodes.InvalidOtpCode);
        }

        var attemptsKey = AttemptsKey(purpose, subject);
        await db.RateLimits.Where(r => r.Key == attemptsKey).ExecuteDeleteAsync(cancellationToken);
        return matched;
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
