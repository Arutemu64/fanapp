using FanFan.Api.Cli;
using FanFan.Api.Configuration;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace FanFan.Tests;

public sealed class BootstrapTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory().FullName;
    private string EnvFile => Path.Combine(_root, ".env");
    private string KeyFile => Path.Combine(_root, "secrets", "private_key.pem");

    public BootstrapTests()
    {
        File.Copy(
            Path.Combine(AppContext.BaseDirectory, "../../../../../.env.example"),
            Path.Combine(_root, ".env.example")
        );
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void BootstrapGeneratesIndependentSecretsAndPreservesThemOnRetry()
    {
        Assert.Equal(0, Run());
        var values = File.ReadLines(EnvFile)
            .Where(line => line.Contains('=') && !line.StartsWith('#'))
            .Select(line => line.Split('=', 2))
            .ToDictionary(pair => pair[0], pair => pair[1], StringComparer.Ordinal);
        string[] secrets =
        [
            values["Database__Password"],
            values["Web__SecretKey"],
            values["Altcha__HmacKey"],
        ];
        Assert.All(secrets, secret => Assert.Matches("^[a-fA-F0-9]{64}$", secret));
        Assert.Equal(3, secrets.Distinct(StringComparer.Ordinal).Count());
        var key = File.ReadAllText(KeyFile);
        Assert.NotEmpty(VapidKeyReader.DeriveApplicationServerKeyFromPrivatePem(key));
        File.AppendAllText(EnvFile, "# local edits\n");
        var saved = File.ReadAllText(EnvFile);
        Assert.Equal(0, Run());
        Assert.Equal(saved, File.ReadAllText(EnvFile));
        Assert.Equal(key, File.ReadAllText(KeyFile));
        foreach (var path in new[] { EnvFile, KeyFile })
        {
            Assert.Equal(
                UnixFileMode.UserRead | UnixFileMode.UserWrite,
                File.GetUnixFileMode(path)
            );
        }
    }

    [Theory]
    [InlineData(".env")]
    [InlineData("secrets/private_key.pem")]
    public void RejectsSharedSecretsWithoutChangingThem(string relativePath)
    {
        Assert.Equal(0, Run());
        var path = Path.Combine(_root, relativePath);
        var original = File.ReadAllBytes(path);
        var ownerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        var shared = ownerOnly | UnixFileMode.GroupRead | UnixFileMode.OtherRead;
        File.SetUnixFileMode(path, shared);
        using var error = new StringWriter(System.Globalization.CultureInfo.InvariantCulture);

        Assert.Equal(1, Run(error: error));
        Assert.Contains(relativePath, error.ToString(), StringComparison.Ordinal);
        Assert.Contains("0600", error.ToString(), StringComparison.Ordinal);
        Assert.Equal(original, File.ReadAllBytes(path));
        Assert.Equal(shared, File.GetUnixFileMode(path));

        File.SetUnixFileMode(path, ownerOnly);
        Assert.Equal(0, Run());
    }

    [Fact]
    public void MissingKeyRequiresExplicitRecovery()
    {
        Assert.Equal(0, Run());
        File.Delete(KeyFile);
        Assert.Equal(1, Run());
        Assert.False(File.Exists(KeyFile));
    }

    [Fact]
    public void InvalidTemplatePublishesNothing()
    {
        File.AppendAllText(Path.Combine(_root, ".env.example"), "\nWeb__SecretKey=duplicate\n");
        Assert.Equal(1, Run());
        Assert.False(File.Exists(EnvFile));
        Assert.False(File.Exists(KeyFile));
    }

    [Fact]
    public void ExistingCredentialsAreNeverReplaced()
    {
        OperatorCli.WriteVapidKey(Path.Combine(_root, "secrets"));
        var key = File.ReadAllText(KeyFile);
        File.WriteAllText(EnvFile, "Database__Password=custom\n");
        File.SetUnixFileMode(EnvFile, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        Assert.Equal(1, Run());
        Assert.Equal("Database__Password=custom\n", File.ReadAllText(EnvFile));
        Assert.Equal(key, File.ReadAllText(KeyFile));
    }

    [Fact]
    public void ProductionBootstrapCannotCreateLocalSecrets()
    {
        Assert.Equal(1, Run(Environments.Production));
        Assert.False(File.Exists(EnvFile));
        Assert.False(File.Exists(KeyFile));
    }

    [Fact]
    public void InvalidExistingKeyBlocksPublication()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(KeyFile)!);
        File.WriteAllText(KeyFile, "invalid");
        File.SetUnixFileMode(KeyFile, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        Assert.Equal(1, Run());
        Assert.False(File.Exists(EnvFile));
        Assert.Equal("invalid", File.ReadAllText(KeyFile));
    }

    private int Run(string environmentName = "Development", TextWriter? error = null)
    {
        var builder = Host.CreateApplicationBuilder(
            new HostApplicationBuilderSettings { EnvironmentName = environmentName }
        );
        return OperatorCli.RunStandalone(
            builder.Configuration,
            builder.Environment,
            ["bootstrap", _root],
            TextWriter.Null,
            error ?? TextWriter.Null
        );
    }
}
