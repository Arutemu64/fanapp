using System.Net;
using System.Text.Json;
using FanFan.Api.Configuration;
using FanFan.Api.Data;
using FanFan.Api.Integrations.TicketsCloud;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace FanFan.Tests;

public sealed partial class TicketTests(PostgresFixture database)
{
    private const string WebhookSecret = "test-tcloud-webhook-secret";

    private sealed class FakeTicketsCloudClient : ITicketsCloudClient
    {
        public Dictionary<string, IReadOnlyList<ExternalTicket>> Orders { get; } =
            new(StringComparer.Ordinal);

        public IAsyncEnumerable<ExternalTicket> FetchAllTicketsAsync(CancellationToken ct) =>
            AsyncEnumerable.Empty<ExternalTicket>();

        public IAsyncEnumerable<RevokedExternalTicket> FetchRevokedTicketsAsync(
            CancellationToken ct
        ) => AsyncEnumerable.Empty<RevokedExternalTicket>();

        public Task<IReadOnlyList<ExternalTicket>> FetchOrderTicketsAsync(
            string orderId,
            CancellationToken ct
        ) => Task.FromResult(Orders.TryGetValue(orderId, out var tickets) ? tickets : []);
    }

    private static WebApplicationFactory<Program> CreateApp(
        WebApplicationFactory<Program> root,
        ITicketsCloudClient? ticketsCloud = null
    ) =>
        root.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
            {
                services.PostConfigure<FanFanOptions>(options =>
                {
                    options.Tcloud.ApiKey = "test-tcloud-api-key";
                    options.Tcloud.WebhookSecret = WebhookSecret;
                });
                if (ticketsCloud is not null)
                {
                    services.RemoveAll<ITicketsCloudClient>();
                    services.AddSingleton(ticketsCloud);
                }
            })
        );

    private static async Task<(HttpClient Client, Guid UserId)> SignInAsync(
        WebApplicationFactory<Program> app,
        string role = "visitor",
        params string[] permissions
    )
    {
        var client = app.CreateClient();
        var token = Guid.NewGuid().ToString("N");
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        var user = new UserEntity { Username = "u" + token[..12], Role = role };
        foreach (var permission in permissions)
        {
            user.Permissions.Add(new UserPermissionEntity { Permission = permission });
        }

        db.Users.Add(user);
        await TestUser.SignInAsync(db, client, user, token);
        return (client, user.Id);
    }

    private static async Task ExpectErrorAsync(
        HttpResponseMessage response,
        HttpStatusCode status,
        string code
    )
    {
        using (response)
        {
            Assert.Equal(status, response.StatusCode);
            var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(code, problem.GetProperty("code").GetString());
        }
    }
}
