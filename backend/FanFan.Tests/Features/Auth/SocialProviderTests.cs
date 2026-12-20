using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using FanFan.Api.Common;
using FanFan.Api.Configuration;
using FanFan.Api.Features.Auth;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace FanFan.Tests;

public sealed class SocialProviderTests
{
    private sealed class ProviderHandler(string jwt) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            var form = await request.Content!.ReadAsStringAsync(cancellationToken);
            switch (request.RequestUri!.AbsoluteUri)
            {
                case "https://oauth.telegram.org/token":
                    Assert.Equal("Basic", request.Headers.Authorization?.Scheme);
                    Assert.Contains("code_verifier=verifier", form, StringComparison.Ordinal);
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = JsonContent.Create(new { id_token = jwt }),
                    };
                case "https://id.vk.ru/oauth2/auth":
                    Assert.Contains("device_id=device", form, StringComparison.Ordinal);
                    Assert.Contains("state=state", form, StringComparison.Ordinal);
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = JsonContent.Create(
                            new { access_token = "test", id_token = "ignored" }
                        ),
                    };
                default:
                    Assert.Equal(
                        "https://id.vk.ru/oauth2/user_info",
                        request.RequestUri.AbsoluteUri
                    );
                    Assert.Contains("access_token=test", form, StringComparison.Ordinal);
                    return new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = JsonContent.Create(new { user = new { user_id = 123 } }),
                    };
            }
        }
    }

    [Fact]
    public async Task ProviderIdentityUsesVerifiedSubjectAndRejectsMismatchedNonce()
    {
        using var rsa = RSA.Create(2048);
        var key = new RsaSecurityKey(rsa) { KeyId = "test" };
        var metadata = new OpenIdConnectConfiguration();
        metadata.SigningKeys.Add(key);
        var token = new JwtSecurityToken(
            "https://oauth.telegram.org",
            "client",
            [new Claim("sub", "subject"), new Claim("id", "321"), new Claim("nonce", "nonce")],
            expires: DateTime.UtcNow.AddMinutes(2),
            signingCredentials: new SigningCredentials(key, SecurityAlgorithms.RsaSha256)
        );
        using var http = new HttpClient(
            new ProviderHandler(new JwtSecurityTokenHandler().WriteToken(token))
        );
        var config = new FanFanOptions();
        config.Bot.ClientId = "client";
        var service = new SocialProviders(
            http,
            Options.Create(config),
            new StaticConfigurationManager<OpenIdConnectConfiguration>(metadata)
        );
        var flow = new OAuthFlow(SocialProvider.Telegram, "state", "verifier", "nonce", null, "/");
        var telegram = await service.ExchangeAsync(flow, "code", "", CancellationToken.None);
        Assert.Equal("subject", telegram.Subject);
        Assert.Equal(321, telegram.ProviderUserId);
        await Assert.ThrowsAsync<SecurityTokenException>(() =>
            service.ExchangeAsync(flow with { Nonce = "other" }, "code", "", CancellationToken.None)
        );
        var vk = await service.ExchangeAsync(
            flow with
            {
                Provider = SocialProvider.Vk,
            },
            "code",
            "device",
            CancellationToken.None
        );
        Assert.Equal("123", vk.Subject);
        Assert.Equal(123, vk.ProviderUserId);
    }
}
