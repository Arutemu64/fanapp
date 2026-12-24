using System.Collections.Concurrent;
using System.Net;
using FanFan.Api.Common;
using FanFan.Api.Common.Identity;
using FanFan.Api.Configuration;
using FanFan.Api.Features.Auth;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace FanFan.Tests;

public sealed partial class AccountTests(PostgresFixture database)
{
    private const string TestRemoteIpHeader = "X-Test-Remote-Ip";
    private const string SyntheticArgon2IdHash =
        "$argon2id$v=19$m=65536,t=3,p=4$fgTJHSlluVCiye4+Ga07qw$0VgYTbl1vGOFCsHIsWgLnHXCKTnoCrk9R0dZsgo417Q";

    private sealed class CapturingMailDelivery : ICodeDelivery
    {
        private readonly ConcurrentDictionary<string, string> _codesByEmail = new(
            StringComparer.OrdinalIgnoreCase
        );

        public bool FailNext { get; set; }

        public string? LastUsername { get; private set; }

        public Task SendAsync(
            string email,
            string? username,
            string code,
            bool confirmation,
            CancellationToken cancellationToken
        )
        {
            if (FailNext)
            {
                FailNext = false;
                throw new UpstreamServiceException(ErrorCodes.EmailDeliveryFailed);
            }

            LastUsername = username;
            _codesByEmail[email] = code;
            return Task.CompletedTask;
        }

        public string GetCode(string email) => _codesByEmail[email];
    }

    private sealed class ConfigurableSocialProviders : ISocialProviders
    {
        public Exception? Failure { get; set; }

        public string Subject { get; set; } = "subject-default";

        public long ProviderUserId { get; set; } = 12345;

        public Task<VerifiedSocialIdentity> ExchangeAsync(
            OAuthFlow flow,
            string code,
            string deviceId,
            CancellationToken cancellationToken
        ) =>
            Failure is { } failure
                ? Task.FromException<VerifiedSocialIdentity>(failure)
                : Task.FromResult(
                    new VerifiedSocialIdentity(flow.Provider, Subject, ProviderUserId)
                );
    }

    private sealed class SimulatedRemoteIpStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
        {
            return app =>
            {
                app.Use(
                    (context, middlewareNext) =>
                    {
                        if (
                            context.Request.Headers.TryGetValue(TestRemoteIpHeader, out var rawIp)
                            && IPAddress.TryParse(rawIp.ToString(), out var parsedIp)
                        )
                        {
                            context.Connection.RemoteIpAddress = parsedIp;
                        }

                        return middlewareNext(context);
                    }
                );
                next(app);
            };
        }
    }

    private async Task<TestHostBundle> CreateTestAppAsync(
        string? altchaHmacKey = null,
        string[]? enabledProviders = null,
        ConfigurableSocialProviders? socialProviders = null,
        TimeProvider? clock = null
    )
    {
        var mail = new CapturingMailDelivery();
        var providers = socialProviders ?? new ConfigurableSocialProviders();
        var root = await database.CreateAppAsync();
        var app = root.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
            {
                services.AddTransient<IStartupFilter, SimulatedRemoteIpStartupFilter>();
                services.PostConfigure<FanFanOptions>(options =>
                {
                    options.Web.EnabledOAuthProviders =
                    [
                        .. (enabledProviders ?? ["vk", "telegram"]),
                    ];
                    options.Bot.ClientId = "test-bot-id";
                    options.Bot.ClientSecret = "test-bot-secret";
                    options.Vk.ClientId = "test-vk-id";
                    options.Vk.ClientSecret = "test-vk-secret";
                    options.Altcha.HmacKey = altchaHmacKey ?? string.Empty;
                });
                services.AddSingleton<ICodeDelivery>(mail);
                services.AddSingleton<ISocialProviders>(providers);
                if (clock is not null)
                {
                    services.AddSingleton(clock);
                }
            })
        );

        return new TestHostBundle(root, app, mail);
    }

    private sealed class TestHostBundle(
        WebApplicationFactory<Program> root,
        WebApplicationFactory<Program> app,
        CapturingMailDelivery mail
    ) : IAsyncDisposable
    {
        public WebApplicationFactory<Program> App { get; } = app;

        public CapturingMailDelivery Mail { get; } = mail;

        public async ValueTask DisposeAsync()
        {
            await App.DisposeAsync();
            await root.DisposeAsync();
        }
    }
}
