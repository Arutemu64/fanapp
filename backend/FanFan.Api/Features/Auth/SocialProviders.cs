using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using FanFan.Api.Common;
using FanFan.Api.Common.Identity;
using FanFan.Api.Configuration;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace FanFan.Api.Features.Auth;

public sealed record OAuthFlow(
    SocialProvider Provider,
    string State,
    string Verifier,
    string Nonce,
    Guid? Initiator,
    string? ReturnPath,
    string? InitiatorSession = null
);

public interface ISocialProviders
{
    Task<VerifiedSocialIdentity> ExchangeAsync(
        OAuthFlow flow,
        string code,
        string deviceId,
        CancellationToken cancellationToken
    );
}

public sealed class SocialProviders(
    HttpClient http,
    IOptions<FanFanOptions> settings,
    IConfigurationManager<OpenIdConnectConfiguration> metadataSource
) : ISocialProviders
{
    private readonly FanFanOptions _options = settings.Value;

    public Task<VerifiedSocialIdentity> ExchangeAsync(
        OAuthFlow flow,
        string code,
        string deviceId,
        CancellationToken cancellationToken
    )
    {
        return flow.Provider switch
        {
            SocialProvider.Telegram => ExchangeTelegramAsync(flow, code, cancellationToken),
            SocialProvider.Vk => ExchangeVkAsync(flow, code, deviceId, cancellationToken),
            _ => throw new ArgumentOutOfRangeException(
                nameof(flow),
                flow.Provider,
                "Unsupported social provider."
            ),
        };
    }

    private async Task<VerifiedSocialIdentity> ExchangeTelegramAsync(
        OAuthFlow flow,
        string code,
        CancellationToken cancellationToken
    )
    {
        var fields = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["code"] = code,
            ["grant_type"] = "authorization_code",
            ["code_verifier"] = flow.Verifier,
            ["redirect_uri"] = SocialAuthService.BuildCallbackUrl(
                _options.Web,
                SocialProvider.Telegram
            ),
            ["client_id"] = _options.Bot.ClientId,
        };

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            "https://oauth.telegram.org/token"
        )
        {
            Content = new FormUrlEncodedContent(fields),
        };
        var credentials = Encoding.UTF8.GetBytes(
            $"{_options.Bot.ClientId}:{_options.Bot.ClientSecret}"
        );
        request.Headers.Authorization = new AuthenticationHeaderValue(
            "Basic",
            Convert.ToBase64String(credentials)
        );

        using var response = await http.SendAsync(request, cancellationToken);
        var tokenPayload = await response
            .EnsureSuccessStatusCode()
            .Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
        var idToken = tokenPayload.GetProperty("id_token").GetString()
            ?? throw new SecurityTokenException("Missing Telegram id_token.");

        var metadata = await metadataSource.GetConfigurationAsync(cancellationToken);
        ClaimsPrincipal principal;
        try
        {
            principal = ValidateTelegramToken(idToken, metadata);
        }
        catch (SecurityTokenSignatureKeyNotFoundException)
        {
            // Refresh in the background for subsequent logins. Never redeem the code again.
            metadataSource.RequestRefresh();
            throw;
        }

        if (principal.FindFirst("nonce")?.Value != flow.Nonce)
        {
            throw new SecurityTokenException("Telegram OIDC nonce mismatch.");
        }

        var subject = principal.FindFirst("sub")?.Value
            ?? throw new SecurityTokenException("Missing Telegram sub claim.");
        var rawId = principal.FindFirst("id")?.Value
            ?? throw new SecurityTokenException("Missing Telegram id claim.");
        var providerUserId = long.Parse(rawId, CultureInfo.InvariantCulture);

        return new VerifiedSocialIdentity(SocialProvider.Telegram, subject, providerUserId);
    }

    private ClaimsPrincipal ValidateTelegramToken(
        string idToken,
        OpenIdConnectConfiguration metadata
    )
    {
        var handler = new JwtSecurityTokenHandler { MapInboundClaims = false };
        return handler.ValidateToken(
            idToken,
            new TokenValidationParameters
            {
                ValidIssuer = "https://oauth.telegram.org",
                ValidAudience = _options.Bot.ClientId,
                IssuerSigningKeys = metadata.SigningKeys,
                ValidAlgorithms = [SecurityAlgorithms.RsaSha256, SecurityAlgorithms.EcdsaSha256],
                ClockSkew = TimeSpan.FromMinutes(1),
            },
            out _
        );
    }

    private async Task<VerifiedSocialIdentity> ExchangeVkAsync(
        OAuthFlow flow,
        string code,
        string deviceId,
        CancellationToken cancellationToken
    )
    {
        var fields = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["code"] = code,
            ["grant_type"] = "authorization_code",
            ["code_verifier"] = flow.Verifier,
            ["redirect_uri"] = SocialAuthService.BuildCallbackUrl(_options.Web, SocialProvider.Vk),
            ["client_id"] = _options.Vk.ClientId,
            ["client_secret"] = _options.Vk.ClientSecret,
            ["device_id"] = deviceId,
            ["state"] = flow.State,
        };

        using var tokenRequest = new HttpRequestMessage(
            HttpMethod.Post,
            "https://id.vk.ru/oauth2/auth"
        )
        {
            Content = new FormUrlEncodedContent(fields),
        };
        using var tokenResponse = await http.SendAsync(tokenRequest, cancellationToken);
        var tokenPayload = await tokenResponse
            .EnsureSuccessStatusCode()
            .Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
        var accessToken = tokenPayload.GetProperty("access_token").GetString()
            ?? throw new InvalidOperationException("Missing VK access_token.");

        using var infoBody = new FormUrlEncodedContent(
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["client_id"] = _options.Vk.ClientId,
                ["access_token"] = accessToken,
            }
        );
        using var infoResponse = await http.PostAsync(
            new Uri("https://id.vk.ru/oauth2/user_info"),
            infoBody,
            cancellationToken
        );
        var profilePayload = await infoResponse
            .EnsureSuccessStatusCode()
            .Content.ReadFromJsonAsync<JsonElement>(cancellationToken);
        var rawUserId = profilePayload.GetProperty("user").GetProperty("user_id").ToString();
        var providerUserId = long.Parse(rawUserId, CultureInfo.InvariantCulture);

        return new VerifiedSocialIdentity(
            SocialProvider.Vk,
            providerUserId.ToString(CultureInfo.InvariantCulture),
            providerUserId
        );
    }
}
