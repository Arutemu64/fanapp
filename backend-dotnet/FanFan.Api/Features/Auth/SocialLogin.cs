using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FanFan.Api.Configuration;
using FanFan.Api.Data;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace FanFan.Api.Features.Auth;

public sealed class SocialLogin(IOptions<FanFanOptions> settings, ISocialProviders providers, Sessions sessions, CurrentUserProvider currentUser,
    IDataProtectionProvider protection, FanFanDbContext db)
{
    private readonly FanFanOptions options = settings.Value;
    private readonly ITimeLimitedDataProtector protector = protection.CreateProtector("oauth-flow").ToTimeLimitedDataProtector();

    public static void Map(WebApplication app)
    {
        app.MapGet("/auth/oauth/providers", (IOptions<FanFanOptions> settings) =>
            new { Providers = settings.Value.Web.DeduplicatedOAuthProviders() }).WithName("list_oauth_providers");
        app.MapGet("/auth/oauth/{provider}/start", (SocialLogin login, HttpContext ctx, string provider) =>
            login.Start(ctx, provider, false)).Produces(302).WithName("start_social_login");
        app.MapGet("/me/connections/{provider}", (SocialLogin login, HttpContext ctx, string provider) =>
            login.Start(ctx, provider, true)).RequireAuthorization().Produces(302).WithName("start_account_link");
        app.MapGet("/auth/oauth/{provider}/callback", (SocialLogin login, HttpContext ctx, string provider) =>
            login.FinishAsync(ctx, provider)).Produces(303).WithName("oauth_callback");
    }

    internal static string Callback(WebOptions web, string provider) =>
        $"{web.NormalizedPublicUrl()}api/auth/oauth/{provider}/callback";

    private static string RandomToken() => WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));

    private static RedirectResult Error(bool link, string reason = "failed", string next = "/")
    {
        if (link)
        {
            return SeeOther("/profile/account?oauthLinkError=" + reason);
        }

        var url = "/login?oauthLoginError=" + reason;
        return SeeOther(next == "/" ? url : QueryHelpers.AddQueryString(url, "next", next));
    }

    private static RedirectResult SeeOther(string path) => new RedirectResult(path);

    private sealed class RedirectResult(string path) : IResult
    {
        public Task ExecuteAsync(HttpContext context)
        {
            context.Response.StatusCode = 303;
            context.Response.Headers.Location = path;
            return Task.CompletedTask;
        }
    }

    private IResult Start(HttpContext ctx, string provider, bool link)
    {
        if (!options.Web.DeduplicatedOAuthProviders().Contains(provider) || (link && currentUser.Id == null))
        {
            return Error(link);
        }

        var next = ctx.Request.Query["next"].ToString();
        if (!next.StartsWith('/') || next.StartsWith("//", StringComparison.Ordinal) ||
            next.Length > 2048 || next.Contains('\\') || next.Any(char.IsControl))
        {
            next = "/";
        }

        var flow = new OAuthFlow(provider, RandomToken(), RandomToken(), RandomToken(),
            link ? currentUser.RequireId() : null, next);
        var ttl = TimeSpan.FromMinutes(10);
        ctx.Response.Cookies.Append("oauth_" + provider, protector.Protect(JsonSerializer.Serialize(flow), ttl),
            new CookieOptions { Path = "/", MaxAge = ttl, Secure = options.Web.CookieSecure, HttpOnly = true, SameSite = SameSiteMode.Lax });
        var telegram = provider == "telegram";
        return Results.Redirect(QueryHelpers.AddQueryString(
            telegram ? "https://oauth.telegram.org/auth" : "https://id.vk.ru/authorize",
            new Dictionary<string, string?>
            {
                ["client_id"] = telegram ? options.Bot.ClientId : options.Vk.ClientId,
                ["redirect_uri"] = Callback(options.Web, provider),
                ["response_type"] = "code",
                ["scope"] = telegram ? "openid profile telegram:bot_access" : "vkid.personal_info email",
                ["state"] = flow.State,
                ["nonce"] = flow.Nonce,
                ["code_challenge_method"] = "S256",
                ["code_challenge"] = WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(flow.Verifier)))
            }));
    }

    private async Task<IResult> FinishAsync(HttpContext ctx, string provider)
    {
        var cookie = "oauth_" + provider;
        if (!options.Web.DeduplicatedOAuthProviders().Contains(provider) ||
            ctx.Request.Cookies[cookie] is not { } value)
        {
            return Error(false);
        }

        ctx.Response.Cookies.Delete(cookie, new CookieOptions { Path = "/", Secure = options.Web.CookieSecure });
        OAuthFlow flow;
        try
        {
            flow = JsonSerializer.Deserialize<OAuthFlow>(protector.Unprotect(value))!;
        }
        catch (CryptographicException)
        {
            return Error(false);
        }
        var link = flow.Initiator.HasValue;
        var query = ctx.Request.Query;
        if (provider != flow.Provider || query["state"].ToString() != flow.State)
        {
            return Error(link);
        }

        if (link && currentUser.Id != flow.Initiator)
        {
            return Error(true, "session_changed");
        }

        if (string.IsNullOrEmpty(query["code"]) || query.ContainsKey("error"))
        {
            return Error(link, query["error"] == "access_denied" ? "cancelled" : "failed", flow.Next);
        }

        try
        {
            var identity = await providers.ExchangeAsync(flow, query["code"].ToString(), query["device_id"].ToString(), ctx.RequestAborted);
            if (identity.ProviderId <= 0 || string.IsNullOrWhiteSpace(identity.Subject))
            {
                return Error(link);
            }

            var user = await db.Set<Account>().SingleOrDefaultAsync(a => a.Identities.Any(i =>
                i.Provider == provider && i.Subject == identity.Subject));
            if (link)
            {
                if (user != null && user.Id != flow.Initiator)
                {
                    return Error(true, "linked_to_another_account");
                }

                var current = currentUser.RequireUser();
                if (user == null && current.Identities.Any(i => i.Provider == provider))
                {
                    return Error(true, "user_already_has_provider");
                }

                if (user == null)
                {
                    current.Identities.Add(identity);
                }

                await db.SaveChangesAsync();
                return SeeOther("/profile/account");
            }
            user ??= new Account { Username = await Names.SuggestAsync(db), Identities = { identity } };
            await sessions.StartAsync(ctx, user);
            return SeeOther(flow.Next);
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or SecurityTokenException or
            KeyNotFoundException or FormatException or InvalidOperationException or ArgumentException or
            DbUpdateException or OverflowException or TaskCanceledException)
        {
            return Error(link, "failed", flow.Next);
        }
    }
}
