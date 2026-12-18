using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FanFan.Api.Common;
using FanFan.Api.Configuration;
using FanFan.Api.Data;
using FanFan.Api.Features.Users;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Npgsql;

namespace FanFan.Api.Features.Auth;

public sealed class SocialAuthService(
    IOptions<FanFanOptions> settings,
    ISocialProviders providers,
    SessionService sessions,
    CurrentUserProvider currentUser,
    IDataProtectionProvider protection,
    FanFanDbContext db,
    TimeProvider clock
)
{
    private const int FlowCookieMinutes = 10;

    private readonly FanFanOptions _options = settings.Value;
    private readonly ITimeLimitedDataProtector _protector = protection
        .CreateProtector("oauth-flow")
        .ToTimeLimitedDataProtector();

    public OAuthProvidersOutput ListEnabledProviders()
    {
        var list = new List<SocialProvider>();
        foreach (var wire in _options.Web.DeduplicatedOAuthProviders())
        {
            if (SocialProvidersCatalog.TryParse(wire, out var parsed))
            {
                list.Add(parsed);
            }
        }

        return new OAuthProvidersOutput(list);
    }

    internal static string BuildCallbackUrl(WebOptions web, SocialProvider provider) =>
        $"{web.NormalizedPublicUrl()}api/auth/oauth/{SocialProvidersCatalog.ToWireValue(provider)}/callback";

    public IResult StartLogin(HttpContext context, SocialProvider provider, string? rawNext)
    {
        var returnPath = SanitizeReturnPath(rawNext);
        if (!IsProviderEnabled(provider))
        {
            return BuildLoginErrorRedirect("failed", returnPath);
        }

        return IssueAuthorizationRedirect(context, provider, initiatorUserId: null, returnPath);
    }

    public IResult StartLink(HttpContext context, SocialProvider provider)
    {
        var userId = currentUser.RequireId();
        if (!IsProviderEnabled(provider))
        {
            return BuildProfileRedirect("failed");
        }

        return IssueAuthorizationRedirect(context, provider, userId, returnPath: null);
    }

    public async Task<IResult> FinishCallbackAsync(
        HttpContext context,
        SocialProvider provider,
        CancellationToken cancellationToken
    )
    {
        var cookieName = FlowCookieName(provider);
        if (
            !IsProviderEnabled(provider)
            || !context.Request.Cookies.TryGetValue(cookieName, out var protectedFlow)
        )
        {
            return BuildLoginErrorRedirect("failed", returnPath: null);
        }

        context.Response.Cookies.Delete(
            cookieName,
            new CookieOptions
            {
                Path = "/",
                Secure = _options.Web.CookieSecure,
                HttpOnly = true,
                SameSite = SameSiteMode.Lax,
            }
        );

        OAuthFlow flow;
        try
        {
            var unprotected = _protector.Unprotect(protectedFlow);
            flow = JsonSerializer.Deserialize<OAuthFlow>(unprotected, FanFanJson.DefaultOptions)
                ?? throw new CryptographicException("Null OAuth flow payload.");
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException)
        {
            return BuildLoginErrorRedirect("failed", returnPath: null);
        }

        var isLinkIntent = flow.Initiator.HasValue;
        var query = context.Request.Query;
        if (flow.Provider != provider || query["state"].ToString() != flow.State)
        {
            return isLinkIntent
                ? BuildProfileRedirect("failed")
                : BuildLoginErrorRedirect("failed", flow.ReturnPath);
        }

        if (isLinkIntent && currentUser.Id != flow.Initiator)
        {
            return BuildProfileRedirect("session_changed");
        }

        if (query.ContainsKey("error") || string.IsNullOrEmpty(query["code"]))
        {
            var reason = query["error"] == "access_denied" ? "cancelled" : "failed";
            return isLinkIntent
                ? BuildProfileRedirect(reason)
                : BuildLoginErrorRedirect(reason, flow.ReturnPath);
        }

        try
        {
            var verified = await providers.ExchangeAsync(
                flow,
                query["code"].ToString(),
                query["device_id"].ToString(),
                cancellationToken
            );

            if (verified.ProviderUserId <= 0 || string.IsNullOrWhiteSpace(verified.Subject))
            {
                return isLinkIntent
                    ? BuildProfileRedirect("failed")
                    : BuildLoginErrorRedirect("failed", flow.ReturnPath);
            }

            return isLinkIntent
                ? await FinishLinkAsync(verified, flow.Initiator!.Value, cancellationToken)
                : await FinishLoginAsync(context, verified, flow.ReturnPath, cancellationToken);
        }
        catch (Exception ex)
            when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested
            )
        {
            if (
                ex
                is HttpRequestException
                    or JsonException
                    or SecurityTokenException
                    or KeyNotFoundException
                    or FormatException
                    or InvalidOperationException
                    or ArgumentException
                    or DbUpdateException
                    or OverflowException
                    or TaskCanceledException
            )
            {
                return isLinkIntent
                    ? BuildProfileRedirect("failed")
                    : BuildLoginErrorRedirect("failed", flow.ReturnPath);
            }

            throw;
        }
    }

    private async Task<IResult> FinishLinkAsync(
        VerifiedSocialIdentity verified,
        Guid initiatorId,
        CancellationToken cancellationToken
    )
    {
        if (currentUser.Id != initiatorId)
        {
            return BuildProfileRedirect("session_changed");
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
                return BuildProfileRedirect("linked_to_another_account");
            }

            if (existingBySubject.ProviderUserId != verified.ProviderUserId)
            {
                existingBySubject.ProviderUserId = verified.ProviderUserId;
                existingBySubject.UpdatedAt = clock.GetUtcNow();
                await db.SaveChangesAsync(cancellationToken);
            }

            await tx.CommitAsync(cancellationToken);
            return BuildSeeOther("/profile/account");
        }

        var alreadyHasProvider = await db.SocialIdentities.AnyAsync(
            s => s.UserId == initiatorId && s.Provider == providerWire,
            cancellationToken
        );
        if (alreadyHasProvider)
        {
            return BuildProfileRedirect("user_already_has_provider");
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
                return BuildProfileRedirect("user_already_has_provider");
            }

            return BuildProfileRedirect("linked_to_another_account");
        }

        return BuildSeeOther("/profile/account");
    }

    private async Task<IResult> FinishLoginAsync(
        HttpContext context,
        VerifiedSocialIdentity verified,
        string? returnPath,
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
            var user = new UserEntity
            {
                Username = await UsernameCatalog.SuggestAvailableAsync(db, cancellationToken),
                Role = UserRoles.ToWireValue(UserRole.Visitor),
            };
            await UsernameCatalog.InsertWithUniqueNumberAsync(db, user, clock, cancellationToken);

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

        await sessions.CreateSessionAsync(context, userId, cancellationToken);
        return BuildSeeOther(returnPath ?? "/");
    }

    private IResult IssueAuthorizationRedirect(
        HttpContext context,
        SocialProvider provider,
        Guid? initiatorUserId,
        string? returnPath
    )
    {
        var flow = new OAuthFlow(
            provider,
            RandomToken(),
            RandomToken(),
            RandomToken(),
            initiatorUserId,
            returnPath
        );

        var ttl = TimeSpan.FromMinutes(FlowCookieMinutes);
        var serialized = JsonSerializer.Serialize(flow, FanFanJson.DefaultOptions);
        context.Response.Cookies.Append(
            FlowCookieName(provider),
            _protector.Protect(serialized, ttl),
            new CookieOptions
            {
                Path = "/",
                MaxAge = ttl,
                Secure = _options.Web.CookieSecure,
                HttpOnly = true,
                SameSite = SameSiteMode.Lax,
            }
        );

        var isTelegram = provider == SocialProvider.Telegram;
        var authorizeEndpoint = isTelegram
            ? "https://oauth.telegram.org/auth"
            : "https://id.vk.ru/authorize";

        var queryParams = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["client_id"] = isTelegram ? _options.Bot.ClientId : _options.Vk.ClientId,
            ["redirect_uri"] = BuildCallbackUrl(_options.Web, provider),
            ["response_type"] = "code",
            ["scope"] = isTelegram
                ? "openid profile telegram:bot_access"
                : "vkid.personal_info email",
            ["state"] = flow.State,
            ["nonce"] = flow.Nonce,
            ["code_challenge_method"] = "S256",
            ["code_challenge"] = WebEncoders.Base64UrlEncode(
                SHA256.HashData(Encoding.ASCII.GetBytes(flow.Verifier))
            ),
        };

        return Results.Redirect(QueryHelpers.AddQueryString(authorizeEndpoint, queryParams));
    }

    private bool IsProviderEnabled(SocialProvider provider) =>
        _options
            .Web.DeduplicatedOAuthProviders()
            .Contains(SocialProvidersCatalog.ToWireValue(provider), StringComparer.Ordinal);

    private static string FlowCookieName(SocialProvider provider) =>
        "oauth_" + SocialProvidersCatalog.ToWireValue(provider);

    private static string RandomToken() =>
        WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));

    private static string? SanitizeReturnPath(string? raw)
    {
        if (
            string.IsNullOrEmpty(raw)
            || !raw.StartsWith('/')
            || raw.StartsWith("//", StringComparison.Ordinal)
            || raw.Length > 2048
            || raw.Contains('\\')
            || raw.Any(char.IsControl)
        )
        {
            return null;
        }

        return raw;
    }

    private static SeeOtherRedirectResult BuildLoginErrorRedirect(string reason, string? returnPath)
    {
        var url = QueryHelpers.AddQueryString("/login", "oauthLoginError", reason);
        if (!string.IsNullOrEmpty(returnPath))
        {
            url = QueryHelpers.AddQueryString(url, "next", returnPath);
        }

        return BuildSeeOther(url);
    }

    private static SeeOtherRedirectResult BuildProfileRedirect(string? reason = null)
    {
        var url = string.IsNullOrEmpty(reason)
            ? "/profile/account"
            : QueryHelpers.AddQueryString("/profile/account", "oauthLinkError", reason);
        return BuildSeeOther(url);
    }

    private static SeeOtherRedirectResult BuildSeeOther(string location) => new(location);

    private sealed class SeeOtherRedirectResult(string location) : IResult
    {
        public Task ExecuteAsync(HttpContext httpContext)
        {
            httpContext.Response.StatusCode = StatusCodes.Status303SeeOther;
            httpContext.Response.Headers.Location = location;
            return Task.CompletedTask;
        }
    }
}
