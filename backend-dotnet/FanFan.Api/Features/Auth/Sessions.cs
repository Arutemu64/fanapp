using System.Security.Cryptography;
using System.Text;
using FanFan.Api.Configuration;
using FanFan.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace FanFan.Api.Features.Auth;

public sealed class Sessions(FanFanDbContext db, TimeProvider clock, IOptions<FanFanOptions> options)
{
    private const string Cookie = "session_id";
    private readonly WebOptions web = options.Value.Web;
    internal LoginSession? Current { get; private set; }

    private static string Digest(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    public async Task<Account?> ReadAsync(HttpContext context)
    {
        if (context.Request.Cookies[Cookie] is not { Length: 64 } token)
        {
            return null;
        }

        var id = Digest(token);
        var now = clock.GetUtcNow();
        Current = await db.Set<LoginSession>().Include(x => x.Account).ThenInclude(x => x.Identities)
            .SingleOrDefaultAsync(x => x.Id == id && x.Expires > now, context.RequestAborted);
        if (Current is null)
        {
            return null;
        }

        if ((now - Current.Touched).TotalSeconds >= web.SessionTouchThresholdSeconds)
        {
            Current.Touched = now;
            Current.Expires = now.AddSeconds(web.SessionTtlSeconds);
            await db.SaveChangesAsync(context.RequestAborted);
            Write(context, token);
        }
        return Current.Account;
    }

    public async Task StartAsync(HttpContext context, Account account)
    {
        var token = RandomNumberGenerator.GetHexString(64);
        var now = clock.GetUtcNow();
        if (Current != null)
        {
            db.Remove(Current);
        }

        db.Add(new LoginSession
        {
            Id = Digest(token),
            Account = account,
            Touched = now,
            Expires = now.AddSeconds(web.SessionTtlSeconds)
        });
        await db.SaveChangesAsync(context.RequestAborted);
        Write(context, token);
    }

    internal async Task RevokeOthersAsync(CancellationToken cancellationToken)
    {
        if (Current is { } current)
        {
            await db.Set<LoginSession>()
                .Where(s => s.AccountId == current.AccountId && s.Id != current.Id)
                .ExecuteDeleteAsync(cancellationToken);
        }
    }

    public async Task<IResult> LogoutAsync(HttpContext context)
    {
        if (Current != null)
        {
            await db.Set<LoginSession>().Where(s => s.Id == Current.Id).ExecuteDeleteAsync(context.RequestAborted);
        }

        context.Response.Cookies.Delete(Cookie, new CookieOptions { Path = "/", Secure = web.CookieSecure });
        return Results.NoContent();
    }

    private void Write(HttpContext context, string token) =>
        context.Response.Cookies.Append(Cookie, token, new CookieOptions
        {
            HttpOnly = true,
            Secure = web.CookieSecure,
            Path = "/",
            SameSite = SameSiteMode.Lax,
            MaxAge = TimeSpan.FromSeconds(web.SessionTtlSeconds)
        });
}
