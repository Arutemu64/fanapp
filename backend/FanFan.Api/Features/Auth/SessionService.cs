using System.Security.Cryptography;
using System.Text;
using FanFan.Api.Common;
using FanFan.Api.Common.Identity;
using FanFan.Api.Configuration;
using FanFan.Api.Data;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace FanFan.Api.Features.Auth;

public sealed class SessionService(
    FanFanDbContext db,
    CurrentUserProvider currentUser,
    IServiceScopeFactory scopes,
    TimeProvider clock,
    IOptions<FanFanOptions> options
)
{
    public const string CookieName = "session_id";

    private readonly WebOptions _web = options.Value.Web;
    private bool _cookieMutated;
    private TimeSpan? _cookieLifetime;

    private DateTimeOffset Expiry(DateTimeOffset createdAt, DateTimeOffset now)
    {
        var sliding = now.AddSeconds(_web.SessionTtlSeconds);
        var absolute = createdAt + AuthSessionEntity.AbsoluteLifetime;
        return sliding < absolute ? sliding : absolute;
    }

    public static string HashToken(string token) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    public async Task<UserEntity?> AuthenticateAsync(
        HttpContext context,
        CancellationToken cancellationToken
    )
    {
        currentUser.Session = null;
        if (
            !context.Request.Cookies.TryGetValue(CookieName, out var token)
            || string.IsNullOrWhiteSpace(token)
            || token.Length is < 32 or > 128
        )
        {
            return null;
        }

        var tokenHash = HashToken(token);
        var now = clock.GetUtcNow();
        var oldest = now - AuthSessionEntity.AbsoluteLifetime;
        var session = await db
            .AuthSessions.Include(s => s.User)
                .ThenInclude(u => u.Permissions)
            .Include(s => s.User)
                .ThenInclude(u => u.SocialIdentities)
            .Include(s => s.User)
                .ThenInclude(u => u.Ticket)
            .SingleOrDefaultAsync(
                s => s.TokenHash == tokenHash && s.ExpiresAt > now && s.CreatedAt > oldest,
                cancellationToken
            );

        if (session is null)
        {
            return null;
        }

        var threshold = TimeSpan.FromSeconds(_web.SessionTouchThresholdSeconds);
        var renewedExpiry = Expiry(session.CreatedAt, now);
        if (session.ExpiresAt - now <= threshold && renewedExpiry > session.ExpiresAt)
        {
            _cookieLifetime = renewedExpiry - now;
            var updated = await db
                .AuthSessions.Where(s => s.TokenHash == tokenHash && s.ExpiresAt > now)
                .ExecuteUpdateAsync(
                    s => s.SetProperty(x => x.ExpiresAt, renewedExpiry),
                    cancellationToken
                );

            if (updated == 0)
            {
                // Another request concurrently logged out or revoked the user's sessions.
                return null;
            }

            context.Response.OnStarting(() =>
            {
                if (!_cookieMutated)
                {
                    AppendCookie(context, token);
                }

                return Task.CompletedTask;
            });
        }

        currentUser.Session = session;
        return session.User;
    }

    internal async Task<string> SaveSessionAsync(
        Guid userId,
        CancellationToken cancellationToken,
        bool verifiedEmail = false,
        DateTimeOffset? originalLogin = null
    )
    {
        var token = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        var now = clock.GetUtcNow();
        var createdAt = originalLogin ?? now;
        var expiresAt = Expiry(createdAt, now);
        _cookieLifetime = expiresAt - now;
        db.AuthSessions.Add(
            new AuthSessionEntity
            {
                TokenHash = HashToken(token),
                UserId = userId,
                ExpiresAt = expiresAt,
                CreatedAt = createdAt,
                EmailVerifiedAt = verifiedEmail ? now : null,
            }
        );
        await db.SaveChangesAsync(cancellationToken);
        return token;
    }

    internal void SetSessionCookie(HttpContext context, string token)
    {
        _cookieMutated = true;
        AppendCookie(context, token);
    }

    // Called inside the credential transaction while the user row is locked.
    internal async Task<string> RotateAsync(CancellationToken ct)
    {
        var session = currentUser.Session ?? throw new AuthenticationAppException();
        var now = clock.GetUtcNow();
        var removed = await db
            .AuthSessions.Where(s => s.TokenHash == session.TokenHash && s.ExpiresAt > now)
            .ExecuteDeleteAsync(ct);
        if (removed == 0 || session.CreatedAt + AuthSessionEntity.AbsoluteLifetime <= now)
        {
            throw new AuthenticationAppException(ErrorCodes.UserNotAuthenticated);
        }

        await db.AuthSessions.Where(s => s.UserId == session.UserId).ExecuteDeleteAsync(ct);
        var userKey = session.UserId.ToString();
        await db
            .AuthCodes.Where(c => c.Value == userKey || c.Subject == session.TokenHash)
            .ExecuteDeleteAsync(ct);
        return await SaveSessionAsync(session.UserId, ct, originalLogin: session.CreatedAt);
    }

    public async Task LogoutAsync(HttpContext context, CancellationToken cancellationToken)
    {
        if (
            context.Request.Cookies.TryGetValue(CookieName, out var token)
            && !string.IsNullOrWhiteSpace(token)
            && token.Length <= 128
        )
        {
            var tokenHash = HashToken(token);
            await using var scope = scopes.CreateAsyncScope();
            var sessionDb = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
            await sessionDb
                .AuthSessions.Where(s => s.TokenHash == tokenHash)
                .ExecuteDeleteAsync(cancellationToken);
        }

        currentUser.Session = null;
        _cookieMutated = true;
        context.Response.Cookies.Delete(
            CookieName,
            new CookieOptions
            {
                Path = "/",
                Secure = _web.CookieSecure,
                SameSite = SameSiteMode.Lax,
                HttpOnly = true,
            }
        );
        context.Response.Headers["Clear-Site-Data"] = "\"cookies\"";
    }

    private void AppendCookie(HttpContext context, string token)
    {
        context.Response.Cookies.Append(
            CookieName,
            token,
            new CookieOptions
            {
                HttpOnly = true,
                Secure = _web.CookieSecure,
                Path = "/",
                SameSite = SameSiteMode.Lax,
                MaxAge = _cookieLifetime,
            }
        );
    }
}
