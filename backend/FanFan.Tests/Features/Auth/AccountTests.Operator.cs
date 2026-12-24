using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using FanFan.Api.Cli;
using Xunit;

namespace FanFan.Tests;

public sealed partial class AccountTests
{
    [Fact]
    public async Task OperatorCreatesOrganizerAndGrantsAndRevokesPermissionsIdempotently()
    {
        await using var host = await CreateTestAppAsync(enabledProviders: ["telegram"]);
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var password = RandomNumberGenerator.GetHexString(32);
        var createExit = await OperatorCli.RunAsync(
            host.App.Services,
            ["users", "create", "ОргКли", "Organizer@Example.org"],
            input: new StringReader(password + "\n"),
            output: stdout,
            error: stderr
        );
        Assert.Equal(0, createExit);

        using var organizer = host.App.CreateClient();
        using var loginForm = JsonContent.Create(
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["email"] = "organizer@example.org",
                ["password"] = password,
            }
        );
        using var foreignLogin = new HttpRequestMessage(HttpMethod.Post, "/auth/login")
        {
            Content = loginForm,
        };
        foreignLogin.Headers.Add("Origin", "https://untrusted.example");
        using var denied = await organizer.SendAsync(foreignLogin);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Assert.False(denied.Headers.Contains("Set-Cookie"));

        using var login = await organizer.PostAsJsonAsync(
            "/auth/login",
            new { email = "organizer@example.org", password }
        );
        Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
        var profile = await organizer.GetFromJsonAsync<JsonElement>("/me");
        Assert.Equal("ОргКли", profile.GetProperty("username").GetString());

        var listEmptyOut = new StringWriter();
        Assert.Equal(
            0,
            await OperatorCli.RunAsync(
                host.App.Services,
                ["permissions", "list", "ОргКли"],
                output: listEmptyOut,
                error: stderr
            )
        );
        Assert.Contains("has no permissions", listEmptyOut.ToString(), StringComparison.Ordinal);

        Assert.Equal(
            0,
            await OperatorCli.RunAsync(
                host.App.Services,
                ["permissions", "grant", "ОргКли", "*"],
                output: stdout,
                error: stderr
            )
        );
        Assert.Equal(
            0,
            await OperatorCli.RunAsync(
                host.App.Services,
                ["permissions", "grant", "ОргКли", "*"],
                output: stdout,
                error: stderr
            )
        );

        var listGrantedOut = new StringWriter();
        Assert.Equal(
            0,
            await OperatorCli.RunAsync(
                host.App.Services,
                ["permissions", "list", "ОргКли"],
                output: listGrantedOut,
                error: stderr
            )
        );
        Assert.Equal("*", listGrantedOut.ToString().Trim());

        Assert.Equal(
            0,
            await OperatorCli.RunAsync(
                host.App.Services,
                ["permissions", "revoke", "ОргКли", "*"],
                output: stdout,
                error: stderr
            )
        );
        Assert.Equal(
            0,
            await OperatorCli.RunAsync(
                host.App.Services,
                ["permissions", "revoke", "ОргКли", "*"],
                output: stdout,
                error: stderr
            )
        );
    }
}
