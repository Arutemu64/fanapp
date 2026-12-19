using System.Security.Cryptography;
using System.Text;
using FanFan.Api.Configuration;

namespace FanFan.Api.Cli;

public static partial class OperatorCli
{
    private static int RunBootstrap(
        IHostEnvironment environment,
        string[] args,
        TextWriter stdout,
        TextWriter stderr
    )
    {
        if (args.Length > 1)
        {
            return WriteUsageError(stderr, "Usage: bootstrap [directory]");
        }
        if (!environment.IsDevelopment())
        {
            throw new InvalidOperationException("Bootstrap requires the Development environment.");
        }

        var root = Path.GetFullPath(args.Length == 1 ? args[0] : "..");
        var envFile = Path.Combine(root, ".env");
        var fresh = !File.Exists(envFile);
        if (!fresh)
        {
            RequireOwnerOnlyAccess(envFile);
        }
        var lines = File.ReadAllLines(fresh ? envFile + ".example" : envFile);
        ValidateLocalSettings(lines, fresh, environment);

        var directory = Path.Combine(root, "secrets");
        var key = Path.Combine(directory, VapidPrivateKeyFileName);
        if (File.Exists(key))
        {
            RequireOwnerOnlyAccess(key);
            VapidKeyReader.DeriveApplicationServerKeyFromPrivatePem(File.ReadAllText(key));
        }
        else if (fresh)
        {
            WriteVapidKey(directory);
        }
        else
        {
            throw new InvalidOperationException(
                "Restore secrets/private_key.pem or explicitly run generate-vapid."
            );
        }

        if (fresh)
        {
            PublishSecret(envFile, Encoding.UTF8.GetBytes(string.Join('\n', lines) + "\n"));
        }
        stdout.WriteLine("Local configuration and VAPID key ready.");
        return 0;
    }

    private static void RequireOwnerOnlyAccess(string path)
    {
        if (HasGroupOrOtherAccess(path))
        {
            throw new InvalidOperationException(
                $"Restrict access to {path} to its owner (0600) before retrying."
            );
        }
    }

    private static void ValidateLocalSettings(
        string[] lines,
        bool fresh,
        IHostEnvironment environment
    )
    {
        var values = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < lines.Length; index++)
        {
            var line = lines[index].Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            var parts = line.Split('=', 2, StringSplitOptions.TrimEntries);
            if (parts.Length != 2 || parts[0].Length == 0)
            {
                throw new InvalidOperationException(
                    "Expected one KEY=value per line in local configuration."
                );
            }

            var name = parts[0];
            var value = parts[1];
            if (fresh && IsTemplateSecret(name, value))
            {
                value = RandomNumberGenerator.GetHexString(64);
                lines[index] = name + "=" + value;
            }
            if (!values.TryAdd(name.Replace("__", ":", StringComparison.Ordinal), value))
            {
                throw new InvalidOperationException("Duplicate setting in local configuration.");
            }
        }

        using var config = new ConfigurationManager();
        config
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json")
            .AddJsonFile("appsettings.Development.json")
            .AddInMemoryCollection(values);
        var options = ValidateConfiguration(config, environment, production: false);
        if (
            string.IsNullOrWhiteSpace(options.Web.SecretKey)
            || string.IsNullOrWhiteSpace(options.Altcha.HmacKey)
        )
        {
            throw new InvalidOperationException(
                "Restore Web__SecretKey and Altcha__HmacKey before retrying."
            );
        }
    }

    private static bool IsTemplateSecret(string name, string value) =>
        name switch
        {
            "Database__Password" => value == "local-only",
            "Web__SecretKey" or "Altcha__HmacKey" => value.Length == 0,
            _ => false,
        };
}
