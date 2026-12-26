using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using FanFan.Api.Common;
using FanFan.Api.Configuration;
using FanFan.Api.Features.Realtime;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Wolverine;
using Xunit;

namespace FanFan.Tests;

public sealed class OpenApiContractTests
{
    [Fact]
    public async Task PublishedDocumentMatchesTheApi()
    {
        await using var root = new WebApplicationFactory<Program>();
        await using var app = CreateDevelopmentFactory(root);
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

    [Fact]
    public async Task PublishedDocumentTargetsOpenApi32WithSseItemSchemaAndProblemDetails()
    {
        await using var root = new WebApplicationFactory<Program>();
        await using var app = CreateDevelopmentFactory(root);
        using var client = app.CreateClient();
        var document = await client.GetFromJsonAsync<JsonObject>("/openapi/v1.json");
        Assert.NotNull(document);
        Assert.Equal("3.2.0", document["openapi"]?.GetValue<string>());

        var itemSchema = document["paths"]
            ?["/events"]?["get"]?["responses"]?["200"]?["content"]?["text/event-stream"]?[
                "itemSchema"
            ]?.AsObject();
        Assert.NotNull(itemSchema);
        Assert.Equal(
            "#/components/schemas/SseEventName",
            itemSchema["properties"]?["event"]?["$ref"]?.GetValue<string>()
        );

        var schemas = document["components"]?["schemas"]?.AsObject();
        Assert.NotNull(schemas);
        var sseValues = schemas["SseEventName"]
            ?["enum"]?.AsArray()
            .Select(node => node!.GetValue<string>())
            .ToArray();
        Assert.Equal(
            Enum.GetValues<SseEventName>().Select(name => name.ToWireValue()).ToArray(),
            sseValues
        );

        var problemProps = schemas["ProblemDetails"]?["properties"]?.AsObject();
        Assert.NotNull(problemProps);
        Assert.False(problemProps.ContainsKey("limits"));
        Assert.True(problemProps.ContainsKey("code"));
        Assert.True(problemProps.ContainsKey("errors"));
        Assert.True(problemProps.ContainsKey("requestId"));

        Assert.False(
            string.IsNullOrWhiteSpace(schemas["LoginRequest"]?["description"]?.GetValue<string>())
        );
    }

    [Fact]
    public async Task ErrorPipelineFormatsStatusPagesValidationAndUnhandledExceptionsInProduction()
    {
        await using var root = new WebApplicationFactory<Program>();
        await using var app = root.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.ConfigureAppConfiguration(
                (_, config) => config.AddInMemoryCollection(ValidProductionSettings())
            );
            builder.ConfigureTestServices(services =>
            {
                services.DisableAllWolverineMessagePersistence();
                services.RemoveAll<HealthCheckService>();
                services.AddSingleton<HealthCheckService, ThrowingHealthCheckService>();
            });
        });

        using var client = app.CreateClient();

        // Unknown route is formatted by UseStatusCodePages + CustomizeProblemDetails.
        using var missingRoute = await client.GetAsync("/no-such-route");
        Assert.Equal(HttpStatusCode.NotFound, missingRoute.StatusCode);
        Assert.Equal(
            ProblemResponseWriter.MediaType,
            missingRoute.Content.Headers.ContentType?.MediaType
        );
        var missingProblem = await missingRoute.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(ErrorCodes.HttpError, missingProblem.GetProperty("code").GetString());
        Assert.Equal("/problems/http-error", missingProblem.GetProperty("type").GetString());
        Assert.False(missingProblem.TryGetProperty("traceId", out _));

        // Built-in Minimal API validation and parameter binding return camelCase VALIDATION_ERROR in Production.
        using var badLogin = new HttpRequestMessage(HttpMethod.Post, "/auth/login")
        {
            Content = JsonContent.Create(new { email = "not-an-email", password = "pw" }),
        };
        badLogin.Headers.Add("X-FanFan-Client", "web");
        using var badLoginRes = await client.SendAsync(badLogin);
        Assert.Equal(HttpStatusCode.BadRequest, badLoginRes.StatusCode);
        var validationProblem = await badLoginRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(ErrorCodes.ValidationError, validationProblem.GetProperty("code").GetString());
        Assert.Equal(
            "/problems/validation-error",
            validationProblem.GetProperty("type").GetString()
        );
        Assert.True(validationProblem.GetProperty("errors").TryGetProperty("email", out _));

        // Unhandled 500 exception returns problem+json even with Accept: text/html and never leaks exception details.
        using var crashReq = new HttpRequestMessage(HttpMethod.Get, "/debug/health");
        crashReq.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/html"));
        crashReq.Headers.Add(RequestContextMiddlewareExtensions.RequestIdHeader, "req-prod-500");
        using var crashRes = await client.SendAsync(crashReq);
        Assert.Equal(HttpStatusCode.InternalServerError, crashRes.StatusCode);
        Assert.Equal(
            ProblemResponseWriter.MediaType,
            crashRes.Content.Headers.ContentType?.MediaType
        );
        var rawCrash = await crashRes.Content.ReadAsStringAsync();
        Assert.DoesNotContain("secret-db-detail", rawCrash, StringComparison.Ordinal);
        using var crashDoc = JsonDocument.Parse(rawCrash);
        var crashProblem = crashDoc.RootElement;
        Assert.Equal(ErrorCodes.InternalError, crashProblem.GetProperty("code").GetString());
        Assert.Equal("/problems/internal-error", crashProblem.GetProperty("type").GetString());
        Assert.Equal("req-prod-500", crashProblem.GetProperty("requestId").GetString());
    }

    private static WebApplicationFactory<Program> CreateDevelopmentFactory(
        WebApplicationFactory<Program> root
    ) =>
        root.WithWebHostBuilder(builder =>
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

    private static Dictionary<string, string?> ValidProductionSettings() =>
        new(StringComparer.Ordinal)
        {
            ["Database:Host"] = "127.0.0.1",
            ["Database:Port"] = "1",
            ["Database:Name"] = "test",
            ["Database:Password"] = "test",
            ["Database:MigrateOnStartup"] = "false",
            ["Web:PublicUrl"] = "https://test.example",
            ["Web:SecretKey"] = RandomNumberGenerator.GetHexString(64),
            ["Altcha:HmacKey"] = RandomNumberGenerator.GetHexString(64),
            ["Mail:Host"] = "smtp.example",
            ["Mail:Port"] = "587",
            ["Mail:Username"] = "test",
            ["Mail:Password"] = "test",
            ["Mail:Sender"] = "test@example.org",
        };

    private sealed class ThrowingHealthCheckService : HealthCheckService
    {
        public override Task<HealthReport> CheckHealthAsync(
            Func<HealthCheckRegistration, bool>? predicate,
            CancellationToken cancellationToken = default
        ) => throw new InvalidOperationException("secret-db-detail");
    }
}
