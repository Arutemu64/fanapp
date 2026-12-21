using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using FanFan.Api.Bootstrap;
using FanFan.Api.Common;
using FanFan.Api.Configuration;
using FanFan.Api.Features.Auth;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using RichardSzalay.MockHttp;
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

    private sealed class RotatingMetadata(SecurityKey key)
        : IConfigurationManager<OpenIdConnectConfiguration>
    {
        private readonly OpenIdConnectConfiguration _metadata = new();
        public int RefreshCount { get; private set; }

        public Task<OpenIdConnectConfiguration> GetConfigurationAsync(CancellationToken cancel) =>
            Task.FromResult(_metadata);

        public void RequestRefresh()
        {
            RefreshCount++;
            _metadata.SigningKeys.Add(key);
        }
    }

    [Fact]
    public async Task TokenEndpointOutageDoesNotReplayAuthorizationCode()
    {
        using var handler = new MockHttpMessageHandler();
        var token = handler
            .When(HttpMethod.Post, "https://oauth.telegram.org/token")
            .Respond(HttpStatusCode.ServiceUnavailable);
        var services = new ServiceCollection();
        services.AddFanFanIntegrations();
        services
            .AddHttpClient(nameof(ISocialProviders))
            .ConfigurePrimaryHttpMessageHandler(() => handler);
        await using var container = services.BuildServiceProvider();
        var service = container.GetRequiredService<ISocialProviders>();
        var flow = new OAuthFlow(SocialProvider.Telegram, "state", "verifier", "nonce", null, "/");

        var error = await Assert.ThrowsAsync<HttpRequestException>(() =>
            service.ExchangeAsync(flow, "code", "", CancellationToken.None)
        );
        Assert.Equal(HttpStatusCode.ServiceUnavailable, error.StatusCode);
        Assert.Equal(1, handler.GetMatchCount(token));
    }

    [Fact]
    public async Task UnknownTelegramSigningKeyRequestsRefreshForNextLogin()
    {
        using var rsa = RSA.Create(2048);
        var key = new RsaSecurityKey(rsa) { KeyId = "rotated" };
        var metadata = new RotatingMetadata(key);
        using var http = new HttpClient(new ProviderHandler(CreateTelegramToken(key)));
        var config = new FanFanOptions();
        config.Bot.ClientId = "client";
        var service = new SocialProviders(http, Options.Create(config), metadata);
        var flow = new OAuthFlow(SocialProvider.Telegram, "state", "verifier", "nonce", null, "/");

        await Assert.ThrowsAsync<SecurityTokenSignatureKeyNotFoundException>(() =>
            service.ExchangeAsync(flow, "code", "", CancellationToken.None)
        );
        Assert.Equal(1, metadata.RefreshCount);
        var identity = await service.ExchangeAsync(flow, "new-code", "", CancellationToken.None);
        Assert.Equal("subject", identity.Subject);
        Assert.Equal(1, metadata.RefreshCount);
    }

    [Fact]
    public async Task ProviderIdentityUsesVerifiedSubjectAndRejectsMismatchedNonce()
    {
        using var rsa = RSA.Create(2048);
        var key = new RsaSecurityKey(rsa) { KeyId = "test" };
        var metadata = new OpenIdConnectConfiguration();
        metadata.SigningKeys.Add(key);
        using var http = new HttpClient(new ProviderHandler(CreateTelegramToken(key)));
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

    private static string CreateTelegramToken(SecurityKey key)
    {
        var token = new JwtSecurityToken(
            "https://oauth.telegram.org",
            "client",
            [new Claim("sub", "subject"), new Claim("id", "321"), new Claim("nonce", "nonce")],
            expires: DateTime.UtcNow.AddMinutes(2),
            signingCredentials: new SigningCredentials(key, SecurityAlgorithms.RsaSha256)
        );
        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
