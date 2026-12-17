using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using FanFan.Api.Configuration;
using FanFan.Api.Data;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace FanFan.Api.Features.Auth;

public sealed record OAuthFlow(string Provider, string State, string Verifier, string Nonce, Guid? Initiator, string Next);

public interface ISocialProviders
{
    Task<SocialIdentity> ExchangeAsync(OAuthFlow flow, string code, string device, CancellationToken ct);
}

public sealed class SocialProviders(HttpClient http, IOptions<FanFanOptions> settings,
    IConfigurationManager<OpenIdConnectConfiguration> metadataSource) : ISocialProviders
{
    private readonly FanFanOptions options = settings.Value;
    public async Task<SocialIdentity> ExchangeAsync(OAuthFlow flow, string code, string device, CancellationToken ct)
    {
        var telegram = flow.Provider == "telegram";
        var fields = new Dictionary<string, string>
        {
            ["code"] = code,
            ["grant_type"] = "authorization_code",
            ["code_verifier"] = flow.Verifier,
            ["redirect_uri"] = SocialLogin.Callback(options.Web, flow.Provider),
            ["client_id"] = telegram ? options.Bot.ClientId : options.Vk.ClientId
        };
        if (!telegram)
        {
            fields["client_secret"] = options.Vk.ClientSecret;
            fields["device_id"] = device;
            fields["state"] = flow.State;
        }
        using var request = new HttpRequestMessage(HttpMethod.Post,
            telegram ? "https://oauth.telegram.org/token" : "https://id.vk.ru/oauth2/auth")
        {
            Content = new FormUrlEncodedContent(fields)
        };
        if (telegram)
        {
            var credentials = Encoding.UTF8.GetBytes($"{options.Bot.ClientId}:{options.Bot.ClientSecret}");
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(credentials));
        }
        using var response = await http.SendAsync(request, ct);
        var token = await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>(ct);
        if (telegram)
        {
            return await TelegramAsync(token.GetProperty("id_token").GetString()!, flow.Nonce, ct);
        }

        using var body = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["client_id"] = options.Vk.ClientId,
            ["access_token"] = token.GetProperty("access_token").GetString()!
        });
        using var info = await http.PostAsync(new Uri("https://id.vk.ru/oauth2/user_info"), body, ct);
        var profile = await info.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>(ct);
        var id = long.Parse(profile.GetProperty("user").GetProperty("user_id").ToString(), CultureInfo.InvariantCulture);
        return new SocialIdentity { Provider = "vk", ProviderId = id, Subject = id.ToString(CultureInfo.InvariantCulture) };
    }

    private async Task<SocialIdentity> TelegramAsync(string token, string nonce, CancellationToken ct)
    {
        var metadata = await metadataSource.GetConfigurationAsync(ct);
        var handler = new JwtSecurityTokenHandler { MapInboundClaims = false };
        var principal = handler.ValidateToken(token, new TokenValidationParameters
        {
            ValidIssuer = "https://oauth.telegram.org",
            ValidAudience = options.Bot.ClientId,
            IssuerSigningKeys = metadata.SigningKeys,
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256, SecurityAlgorithms.EcdsaSha256],
            ClockSkew = TimeSpan.FromMinutes(1)
        }, out _);
        if (principal.FindFirst("nonce")?.Value != nonce)
        {
            throw new SecurityTokenException();
        }

        return new SocialIdentity
        {
            Provider = "telegram",
            Subject = principal.FindFirst("sub")?.Value ?? throw new SecurityTokenException(),
            ProviderId = long.Parse(principal.FindFirst("id")?.Value ?? throw new SecurityTokenException(), CultureInfo.InvariantCulture)
        };
    }
}
