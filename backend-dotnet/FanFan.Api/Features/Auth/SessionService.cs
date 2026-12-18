using System.Security.Cryptography;
using System.Text;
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

    public static string HashToken(string token) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    public async Task<UserEntity?> AuthenticateAsync(
        HttpContext context,
        CancellationToken cancellationToken
    )
    {
        currentUser.User = null;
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
        var session = await db
            .AuthSessions.Include(s => s.User)
                .ThenInclude(u => u.Permissions)
            .Include(s => s.User)
                .ThenInclude(u => u.SocialIdentities)
            .Include(s => s.User)
                .ThenInclude(u => u.Ticket)
            .SingleOrDefaultAsync(
                s => s.TokenHash == tokenHash && s.ExpiresAt > now,
                cancellationToken
            );

        if (session is null)
        {
            return null;
        }

        var threshold = TimeSpan.FromSeconds(Math.Max(1, _web.SessionTouchThresholdSeconds));
        if (session.ExpiresAt - now <= threshold)
        {
            var renewedExpiry = now.AddSeconds(_web.SessionTtlSeconds);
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

        currentUser.User = session.User;
        return session.User;
    }

    public async Task CreateSessionAsync(
        HttpContext context,
        Guid userId,
        CancellationToken cancellationToken
    )
    {
        var token = await SaveSessionAsync(userId, cancellationToken);
        SetSessionCookie(context, token);
    }

    internal async Task<string> SaveSessionAsync(Guid userId, CancellationToken cancellationToken)
    {
        var token = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        var now = clock.GetUtcNow();
        db.AuthSessions.Add(
            new AuthSessionEntity
            {
                TokenHash = HashToken(token),
                UserId = userId,
                ExpiresAt = now.AddSeconds(_web.SessionTtlSeconds),
                CreatedAt = now,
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

    public Task RevokeUserSessionsAsync(Guid userId, CancellationToken cancellationToken) =>
        db.AuthSessions.Where(s => s.UserId == userId).ExecuteDeleteAsync(cancellationToken);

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

        currentUser.User = null;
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
                MaxAge = TimeSpan.FromSeconds(_web.SessionTtlSeconds),
            }
        );
    }
}
