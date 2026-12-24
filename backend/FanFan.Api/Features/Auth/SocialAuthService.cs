using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FanFan.Api.Common;
using FanFan.Api.Common.Identity;
using FanFan.Api.Configuration;
using FanFan.Api.Data;
using FanFan.Api.Features.Settings;
using FanFan.Api.Features.Users;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Polly.CircuitBreaker;
using Polly.Timeout;

namespace FanFan.Api.Features.Auth;

public sealed class SocialAuthService(
    IOptions<FanFanOptions> settings,
    ISocialProviders providers,
    PublicDeploymentResponse deployment,
    SessionService sessions,
    FanFanDbContext db,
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

    internal static string BuildCallbackUrl(WebOptions web, SocialProvider provider) =>
        $"{web.NormalizedPublicUrl()}api/auth/oauth/{SocialProvidersCatalog.ToWireValue(provider)}/callback";

    public IResult StartLogin(HttpContext context, SocialProvider provider, string? rawNext)
    {
        var returnPath = SanitizeReturnPath(rawNext);
        if (!IsProviderEnabled(provider))
        {
            return BuildLoginErrorRedirect("failed", returnPath);
        }

        return Results.Redirect(BeginFlow(context, provider, initiatorUserId: null, returnPath));
    }

    public AccountLinkResponse StartLink(HttpContext context, SocialProvider provider)
    {
        currentUser.RequireRecentSession();
        var userId = currentUser.RequireId();
        if (!IsProviderEnabled(provider))
        {
            throw new AccessDeniedException();
        }

        return new AccountLinkResponse(
            new Uri(BeginFlow(context, provider, userId, returnPath: null))
        );
    }

    public async Task UnlinkAsync(
        HttpContext context,
        SocialProvider provider,
        CancellationToken ct
    )
    {
        currentUser.RequireRecentSession();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!await accounts.UnlinkSocialAccountAsync(provider, ct))
        {
            return;
        }

        var token = await sessions.RotateAsync(ct);
        await tx.CommitAsync(ct);
        sessions.SetSessionCookie(context, token);
    }

    public async Task<IResult> FinishCallbackAsync(
        HttpContext context,
        SocialProvider provider,
        CancellationToken cancellationToken
    )
    {
        var flow = ConsumeFlowCookie(context, provider);
        if (flow is null)
        {
            return BuildLoginErrorRedirect("failed", returnPath: null);
        }

        var query = context.Request.Query;
        var error = ValidateCallback(flow, provider, query);
        if (error is not null)
        {
            return error;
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
                return BuildFailureRedirect(flow);
            }

            if (flow.Initiator is { } initiator)
            {
                return await FinishLinkAsync(context, verified, initiator, cancellationToken);
            }

            return await FinishLoginAsync(context, verified, flow.ReturnPath, cancellationToken);
        }
        catch (AppException)
        {
            return flow.Initiator.HasValue
                ? BuildProfileRedirect("session_changed")
                : BuildLoginErrorRedirect("failed", flow.ReturnPath);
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
                return BuildFailureRedirect(flow);
            }

            throw;
        }
    }

    private OAuthFlow? ConsumeFlowCookie(HttpContext context, SocialProvider provider)
    {
        var cookieName = FlowCookieName(provider);
        if (
            !IsProviderEnabled(provider)
            || !context.Request.Cookies.TryGetValue(cookieName, out var protectedFlow)
        )
        {
            return null;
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

        try
        {
            var unprotected = _protector.Unprotect(protectedFlow);
            return JsonSerializer.Deserialize<OAuthFlow>(unprotected, FanFanJson.DefaultOptions)
                ?? throw new CryptographicException("Null OAuth flow payload.");
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException)
        {
            return null;
        }
    }

    private SeeOtherRedirectResult? ValidateCallback(
        OAuthFlow flow,
        SocialProvider provider,
        IQueryCollection query
    )
    {
        if (flow.Provider != provider || query["state"].ToString() != flow.State)
        {
            return BuildFailureRedirect(flow);
        }

        if (flow.Initiator.HasValue && HasLinkSessionChanged(flow))
        {
            return BuildProfileRedirect("session_changed");
        }

        if (query.ContainsKey("error") || string.IsNullOrEmpty(query["code"]))
        {
            var reason = query["error"] == "access_denied" ? "cancelled" : "failed";
            return BuildFailureRedirect(flow, reason);
        }

        return null;
    }

    private static SeeOtherRedirectResult BuildFailureRedirect(
        OAuthFlow flow,
        string reason = "failed"
    ) =>
        flow.Initiator.HasValue
            ? BuildProfileRedirect(reason)
            : BuildLoginErrorRedirect(reason, flow.ReturnPath);

    private async Task<IResult> FinishLinkAsync(
        HttpContext context,
        VerifiedSocialIdentity verified,
        Guid initiator,
        CancellationToken cancellationToken
    )
    {
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
        var reason = await accounts.FinishLinkAsync(verified, initiator, cancellationToken);
        if (reason is null)
        {
            currentUser.RequireRecentSession();
            var token = await sessions.RotateAsync(cancellationToken);
            await tx.CommitAsync(cancellationToken);
            sessions.SetSessionCookie(context, token);
        }
        return BuildProfileRedirect(reason);
    }

    private async Task<IResult> FinishLoginAsync(
        HttpContext context,
        VerifiedSocialIdentity verified,
        string? returnPath,
        CancellationToken cancellationToken
    )
    {
        await using var login = await db.Database.BeginTransactionAsync(cancellationToken);
        var userId = await accounts.ResolveLoginAsync(verified, cancellationToken);
        var loginToken = await sessions.SaveSessionAsync(userId, cancellationToken);
        await login.CommitAsync(cancellationToken);
        sessions.SetSessionCookie(context, loginToken);
        return BuildSeeOther(returnPath ?? "/");
    }

    private bool HasLinkSessionChanged(OAuthFlow flow) =>
        currentUser.Id != flow.Initiator
        || !currentUser.RecentlyAuthenticated
        || currentUser.Session?.TokenHash != flow.InitiatorSession;

    private string BeginFlow(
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
            returnPath,
            initiatorUserId.HasValue ? currentUser.RequireRecentSession() : null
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
            ["scope"] = isTelegram ? "openid profile telegram:bot_access" : "vkid.personal_info",
            ["state"] = flow.State,
            ["nonce"] = flow.Nonce,
            ["code_challenge_method"] = "S256",
            ["code_challenge"] = WebEncoders.Base64UrlEncode(
                SHA256.HashData(Encoding.ASCII.GetBytes(flow.Verifier))
            ),
        };

        return QueryHelpers.AddQueryString(authorizeEndpoint, queryParams);
    }

    private bool IsProviderEnabled(SocialProvider provider) =>
        deployment.SocialProviders.Contains(provider);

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
