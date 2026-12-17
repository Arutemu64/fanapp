using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Security.Cryptography;
using FanFan.Api.Common;
using FanFan.Api.Data;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FanFan.Api.Features.Auth;

public sealed record RequestLoginCodeBody(string Email, string? CaptchaToken) : IInputModel;
public sealed record ChangeEmailInput(string NewEmail) : IInputModel;
public sealed record ConfirmEmailCodeInput([property: Required, RegularExpression("[0-9]{6}")] string Code) : IInputModel;
public sealed record LoginWithCodeInput(string Email, [property: Required, RegularExpression("[0-9]{6}")] string Code) : IInputModel;

public sealed class EmailCodes(FanFanDbContext db, TimeProvider clock, Sessions sessions, CurrentUserProvider currentUser, Captcha captcha,
    ICodeDelivery delivery, IDataProtectionProvider protection)
{
    private sealed record IssuedCode(Guid AccountId, string Value);

    private static string Login(string email) => $"login:{email}";
    private string Confirmation => $"confirm:{currentUser.RequireId()}";

    public static void Map(WebApplication app)
    {
        var group = app.MapGroup("").RequireRateLimiting("login");
        group.MapGet("/auth/captcha-challenge", async (Captcha service) =>
            new { Challenge = await service.IssueAsync() }).WithName("get_captcha_challenge");
        group.MapPost("/auth/request-login-code", (HttpContext ctx, EmailCodes service) => service.RequestAsync(ctx, false))
            .Accepts<RequestLoginCodeBody>("application/json").Produces(204).WithName("request_login_code");
        group.MapPost("/me/email", (HttpContext ctx, EmailCodes service) => service.RequestAsync(ctx, true))
            .Accepts<ChangeEmailInput>("application/json").Produces(204).RequireAuthorization().WithName("change_current_user_email");
        group.MapPost("/auth/login-with-code", (HttpContext ctx, EmailCodes service) => service.VerifyAsync(ctx, false))
            .Accepts<LoginWithCodeInput>("application/json").Produces(204).WithName("login_with_code");
        group.MapPost("/auth/confirm-email-code", (HttpContext ctx, EmailCodes service) => service.VerifyAsync(ctx, true))
            .Accepts<ConfirmEmailCodeInput>("application/json").Produces(204).RequireAuthorization().WithName("confirm_email_code");
    }

    private async Task<IResult> RequestAsync(HttpContext ctx, bool change)
    {
        string email;
        if (change)
        {
            var input = await InputModelBinder.BindAndValidateAsync<ChangeEmailInput>(ctx, ctx.RequestAborted);
            email = Passwords.Normalize(input.NewEmail);
            if (currentUser.RequireUser().Email == email)
            {
                return Results.NoContent();
            }

            if (await db.Set<Account>().AnyAsync(x => x.Email == email))
            {
                throw new ConflictException("EMAIL_ALREADY_EXISTS");
            }
        }
        else
        {
            var input = await InputModelBinder.BindAndValidateAsync<RequestLoginCodeBody>(ctx, ctx.RequestAborted);
            email = Passwords.Normalize(input.Email);
            await captcha.VerifyAsync(input.CaptchaToken);
        }

        var id = change ? Confirmation : Login(email);
        var now = clock.GetUtcNow();
        var lifetime = TimeSpan.FromMinutes(change ? 60 : 15);
        var code = RandomNumberGenerator.GetInt32(1000000).ToString("D6", CultureInfo.InvariantCulture);
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({id}, 0))");
        var entry = await db.Set<EmailCode>().FindAsync(id);
        if (entry == null)
        {
            entry = new EmailCode { Id = id, Email = email, Digest = "" };
            db.Add(entry);
        }
        else if (entry.Expires - lifetime > now.AddMinutes(-1))
        {
            throw new RateLimitedException("EMAIL_CODE_REQUEST_TOO_FAST", 60);
        }
        else if (entry.Attempts >= 5 && entry.Expires > now)
        {
            throw new RateLimitedException("TOO_MANY_OTP_ATTEMPTS", 900);
        }
        var account = change ? currentUser.RequireUser() :
            await db.Set<Account>().SingleOrDefaultAsync(x => x.Email == email);
        if (account == null)
        {
            account = new Account { Email = email, Username = await Names.SuggestAsync(db) };
            db.Add(account);
        }

        entry.Email = email;
        var issued = new IssuedCode(account.Id, code);
        entry.Digest = protection.CreateProtector(id, email).Protect(System.Text.Json.JsonSerializer.Serialize(issued));
        entry.Expires = now + lifetime;
        entry.Attempts = 0;
        await db.SaveChangesAsync();
        await delivery.SendAsync(email, code, change, ctx.RequestAborted);
        await tx.CommitAsync();
        return Results.NoContent();
    }

    private async Task<IResult> VerifyAsync(HttpContext ctx, bool change)
    {
        string id;
        string code;
        if (change)
        {
            id = Confirmation;
            code = (await InputModelBinder.BindAndValidateAsync<ConfirmEmailCodeInput>(ctx, ctx.RequestAborted)).Code;
        }
        else
        {
            var input = await InputModelBinder.BindAndValidateAsync<LoginWithCodeInput>(ctx, ctx.RequestAborted);
            id = Login(Passwords.Normalize(input.Email));
            code = input.Code;
        }

        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({id}, 0))");
        var entry = await db.Set<EmailCode>().FindAsync(id);
        if (entry == null || entry.Expires <= clock.GetUtcNow())
        {
            throw new ConstraintViolationException("INVALID_OTP_CODE");
        }

        if (entry.Attempts >= 5)
        {
            throw new RateLimitedException("TOO_MANY_OTP_ATTEMPTS", 900);
        }

        IssuedCode issued;
        try
        {
            var json = protection.CreateProtector(id, entry.Email).Unprotect(entry.Digest);
            issued = System.Text.Json.JsonSerializer.Deserialize<IssuedCode>(json)!;
        }
        catch (CryptographicException)
        {
            throw new ConstraintViolationException("INVALID_OTP_CODE");
        }

        if (issued.Value != code)
        {
            entry.Attempts++;
            if (entry.Attempts == 5)
            {
                entry.Expires = clock.GetUtcNow().AddMinutes(15);
            }
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            throw new ConstraintViolationException("INVALID_OTP_CODE");
        }
        db.Remove(entry);
        if (change)
        {
            currentUser.RequireUser().Email = entry.Email;
            try
            {
                await db.SaveChangesAsync();
            }
            catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                throw new ConflictException("EMAIL_ALREADY_EXISTS");
            }
        }
        else
        {
            var account = await db.Set<Account>()
                .FromSql($"SELECT *, xmin FROM \"Account\" WHERE \"Id\" = {issued.AccountId} AND \"Email\" = {entry.Email} FOR UPDATE")
                .SingleOrDefaultAsync() ?? throw new ConstraintViolationException("INVALID_OTP_CODE");
            await sessions.StartAsync(ctx, account);
        }
        await tx.CommitAsync();
        return Results.NoContent();
    }
}
