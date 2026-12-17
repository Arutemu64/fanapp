using System.Net.Http.Json;
using System.Text.Json;
using FanFan.Api.Configuration;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FanFan.Tests;

public sealed class OpenApiContractTests
{
    [Fact]
    public async Task ImplementedOperationsMatchReferenceContract()
    {
        await using var root = new WebApplicationFactory<Program>();
        await using var app = root.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.PostConfigure<DatabaseOptions>(options =>
            {
                options.MigrateOnStartup = false;
                options.Password = "test";
            })));
        using var client = app.CreateClient();
        var document = await client.GetFromJsonAsync<JsonElement>("/openapi/v1.json");
        using var reference = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "openapi.json")));
        CompareModels(reference.RootElement, document);
        foreach (var route in reference.RootElement.GetProperty("paths").EnumerateObject())
        {
            if (!route.Name.StartsWith("/auth/", StringComparison.Ordinal) &&
                !(route.Name.StartsWith("/me", StringComparison.Ordinal) && route.Name != "/me/ticket"))
            {
                continue;
            }

            foreach (var method in route.Value.EnumerateObject())
            {
                var operation = document.GetProperty("paths").GetProperty(route.Name).GetProperty(method.Name);
                Assert.Equal(Text(method.Value, "operationId"), Text(operation, "operationId"));
                var success = method.Value.GetProperty("responses").EnumerateObject().First().Name;
                Assert.True(operation.GetProperty("responses").TryGetProperty(success, out _), route.Name);
            }
        }
        CompareOperations(reference.RootElement.GetProperty("paths"), document.GetProperty("paths"));
    }

    private static void CompareModels(JsonElement reference, JsonElement document)
    {
        var schemas = document.GetProperty("components").GetProperty("schemas");
        var expected = reference.GetProperty("components").GetProperty("schemas");
        string[] models = ["PublicConfigDTO", "PublicDeploymentDTO", "PublicNotificationsDTO", "AppSettingsDTO", "UpdateAppSettingsInput", "HealthCheckOutput"];
        foreach (var model in models)
        {
            var actual = schemas.GetProperty(model.Replace("DTO", "Dto", StringComparison.Ordinal));
            var contract = expected.GetProperty(model);
            Assert.Equal(Text(contract, "type"), Text(actual, "type"));
            if (model == "UpdateAppSettingsInput")
            {
                Assert.Equal(contract.GetProperty("additionalProperties").GetBoolean(), actual.GetProperty("additionalProperties").GetBoolean());
            }

            Assert.Equal(Names(contract, "required"), Names(actual, "required"));
            Assert.Equal(Names(contract, "properties"), Names(actual, "properties"));
            foreach (var field in contract.GetProperty("properties").EnumerateObject())
            {
                var property = actual.GetProperty("properties").GetProperty(field.Name);
                Assert.Equal(Types(field.Value).Order(StringComparer.Ordinal), Types(property).Order(StringComparer.Ordinal));
                Assert.Equal(Format(field.Value), Format(property));
                Assert.Equal(Text(field.Value, "const"), Text(property, "const"));
                if (model == "UpdateAppSettingsInput")
                {
                    Assert.Equal(Limit(field.Value, "minimum"), Limit(property, "minimum"));
                    Assert.Equal(Limit(field.Value, "maximum"), Limit(property, "maximum"));
                }
            }
        }
    }

    private static void CompareOperations(JsonElement reference, JsonElement paths)
    {
        foreach (var route in new[] { "/config", "/settings", "/debug/health" })
        {
            foreach (var method in reference.GetProperty(route).EnumerateObject())
            {
                var operation = paths.GetProperty(route).GetProperty(method.Name);
                Assert.Equal(method.Value.GetProperty("operationId").GetString(), operation.GetProperty("operationId").GetString());
                if (method.Value.TryGetProperty("requestBody", out var body))
                {
                    var request = operation.GetProperty("requestBody");
                    Assert.Equal(body.GetProperty("required").GetBoolean(), request.GetProperty("required").GetBoolean());
                    CompareContent(body, request);
                }

                Assert.Equal(Names(method.Value, "responses"), Names(operation, "responses"));
                foreach (var response in method.Value.GetProperty("responses").EnumerateObject())
                {
                    CompareContent(response.Value, operation.GetProperty("responses").GetProperty(response.Name));
                }
            }
        }
    }

    private static void CompareContent(JsonElement expected, JsonElement actual)
    {
        Assert.Equal(Names(expected, "content"), Names(actual, "content"));
        foreach (var media in Names(expected, "content"))
        {
            var contract = expected.GetProperty("content").GetProperty(media).GetProperty("schema");
            var schema = actual.GetProperty("content").GetProperty(media).GetProperty("schema");
            Assert.Equal(Reference(contract), Reference(schema));
        }
    }

    private static string[] Names(JsonElement schema, string key)
    {
        if (!schema.TryGetProperty(key, out var value))
        {
            return [];
        }

        var names = value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray().Select(item => item.GetString()!)
            : value.EnumerateObject().Select(item => item.Name);
        return names.Order(StringComparer.Ordinal).ToArray();
    }

    private static string Reference(JsonElement schema) =>
        schema.GetProperty("$ref").GetString()!.Replace("DTO", "Dto", StringComparison.Ordinal);

    // Python emits nullable fields as anyOf, ASP.NET Core uses a type array.
    private static IEnumerable<string> Types(JsonElement schema)
    {
        if (schema.TryGetProperty("anyOf", out var alternatives))
        {
            return alternatives.EnumerateArray().SelectMany(Types);
        }

        if (schema.TryGetProperty("$ref", out _))
        {
            return [Reference(schema)];
        }

        return schema.GetProperty("type").ValueKind == JsonValueKind.Array
            ? Names(schema, "type")
            : [schema.GetProperty("type").GetString()!];
    }

    private static string? Format(JsonElement schema) =>
        schema.TryGetProperty("anyOf", out var alternatives)
            ? alternatives.EnumerateArray().Select(Format).SingleOrDefault(value => value is not null)
            : Text(schema, "format");

    private static string? Text(JsonElement schema, string key) =>
        schema.TryGetProperty(key, out var value) ? value.GetString() : null;

    private static decimal? Limit(JsonElement schema, string key) =>
        schema.TryGetProperty(key, out var value) ? value.GetDecimal() : null;
}
