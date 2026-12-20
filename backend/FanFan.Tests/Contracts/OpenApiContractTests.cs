using System.Net.Http.Json;
using System.Text.Json.Nodes;
using FanFan.Api.Configuration;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Wolverine;
using Xunit;

namespace FanFan.Tests;

public sealed class OpenApiContractTests
{
    [Fact]
    public async Task PublishedDocumentMatchesTheApi()
    {
        await using var root = new WebApplicationFactory<Program>();
        await using var app = root.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
            {
                services.DisableAllWolverineMessagePersistence();
                services.PostConfigure<DatabaseOptions>(options =>
                {
                    options.MigrateOnStartup = false;
                    options.Password = "test";
                });
            })
        );
        using var client = app.CreateClient();
        var document = await client.GetFromJsonAsync<JsonObject>("/openapi/v1.json");
        Assert.NotNull(document);
        document.Remove("servers");
        var snapshot = JsonNode.Parse(
            await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "openapi.json"))
        );
        Assert.True(
            JsonNode.DeepEquals(snapshot, document),
            "Regenerate the API contract with just frontend-generate-api."
        );
    }
}
