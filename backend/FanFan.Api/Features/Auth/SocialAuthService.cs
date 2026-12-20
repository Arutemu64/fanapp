using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FanFan.Api.Common;
using FanFan.Api.Common.Identity;
using FanFan.Api.Configuration;
using FanFan.Api.Data;
using FanFan.Api.Features.Users;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using Polly.CircuitBreaker;
using Polly.Timeout;

namespace FanFan.Api.Features.Auth;

public sealed class SocialAuthService(
    IOptions<FanFanOptions> settings,
    ISocialProviders providers,
    SessionService sessions,
    CurrentUserProvider currentUser,
    IDataProtectionProvider protection,
    SocialAccountService accounts
)
{
    private const int FlowCookieMinutes = 10;

    private readonly FanFanOptions _options = settings.Value;
    private readonly ITimeLimitedDataProtector _protector = protection
        .CreateProtector("oauth-flow")
        .ToTimeLimitedDataProtector();

    public OAuthProvidersResponse ListEnabledProviders()
    {
        var list = new List<SocialProvider>();
        foreach (var wire in _options.Web.DeduplicatedOAuthProviders())
        {
            if (SocialProvidersCatalog.TryParse(wire, out var parsed))
            {
                list.Add(parsed);
            }
        }

        return new OAuthProvidersResponse(list);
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

            if (isLinkIntent)
            {
                var reason = await accounts.FinishLinkAsync(
                    verified,
                    flow.Initiator!.Value,
                    cancellationToken
                );
                return BuildProfileRedirect(reason);
            }
            var userId = await accounts.ResolveLoginAsync(verified, cancellationToken);
            await sessions.CreateSessionAsync(context, userId, cancellationToken);
            return BuildSeeOther(flow.ReturnPath ?? "/");
        }
        catch (Exception ex)
            when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested
            )
        {
            if (
                ex
                is HttpRequestException
                    or TimeoutRejectedException
                    or BrokenCircuitException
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
