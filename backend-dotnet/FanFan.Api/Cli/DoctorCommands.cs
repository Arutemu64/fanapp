using FanFan.Api.Configuration;
using Microsoft.Extensions.Options;

namespace FanFan.Api.Cli;

public static partial class OperatorCli
{
    private const string DefaultPushSubscriberPlaceholder = "your-email@example.com";

    private static int RunDoctor(
        IConfiguration configuration,
        IHostEnvironment environment,
        string[] args,
        TextWriter stdout,
        TextWriter stderr
    )
    {
        var production = false;
        string? secretsDir = null;
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--production")
            {
                production = true;
            }
            else if (args[i] == "--secrets-dir" && i + 1 < args.Length)
            {
                secretsDir = args[++i];
            }
            else
            {
                return WriteUsageError(
                    stderr,
                    "Usage: doctor [--production] [--secrets-dir <dir>]"
                );
            }
        }

        var lines = RunDoctorChecks(configuration, environment, production, secretsDir);
        foreach (var line in lines)
        {
            stdout.WriteLine(line);
        }

        return 0;
    }

    public static IReadOnlyList<string> RunDoctorChecks(
        IConfiguration configuration,
        IHostEnvironment environment,
        bool production,
        string? secretsDir = null
    )
    {
        var options = ValidateConfiguration(configuration, environment, production);
        var report = new List<string>();
        CheckVapidKeys(options.Push, environment.ContentRootPath, secretsDir, report);
        AppendStatusSummary(options, environment, report);
        return report;
    }

    private static FanFanOptions ValidateConfiguration(
        IConfiguration configuration,
        IHostEnvironment environment,
        bool production
    )
    {
        var failures = new List<string>();
        var dbOptions = new DatabaseOptions();
        configuration.GetSection("Database").Bind(dbOptions);
        var databaseResult = new DatabaseOptionsValidator().Validate(
            Options.DefaultName,
            dbOptions
        );
        if (databaseResult.Failed)
        {
            failures.AddRange(databaseResult.Failures);
        }

        var options = new FanFanOptions();
        configuration.Bind(options);
        if (production && !environment.IsProduction())
        {
            failures.Add("Deployment requires the Production environment.");
        }

        var validator = new FanFanOptionsValidator(environment);
        var validationResult = validator.Validate(Options.DefaultName, options);
        if (validationResult.Failed)
        {
            failures.AddRange(validationResult.Failures);
        }

        if (
            production
            && string.Equals(
                options.Push.Subscriber,
                DefaultPushSubscriberPlaceholder,
                StringComparison.OrdinalIgnoreCase
            )
        )
        {
            failures.Add("Set Push:Subscriber to a real contact email.");
        }

        if (failures.Count > 0)
        {
            throw new InvalidOperationException(string.Join(" ", failures));
        }

        return options;
    }

    private static void CheckVapidKeys(
        PushOptions push,
        string contentRootPath,
        string? secretsDir,
        List<string> report
    )
    {
        var privatePath = secretsDir is not null
            ? Path.Combine(secretsDir, VapidPrivateKeyFileName)
            : ResolveConfigPath(push.PrivateKeyPath, contentRootPath);

        if (!File.Exists(privatePath))
        {
            throw new InvalidOperationException(
                "VAPID private key is missing. Run generate-vapid or configure Push:PrivateKeyPath."
            );
        }

        _ = VapidKeyReader.DeriveApplicationServerKeyFromPrivatePem(File.ReadAllText(privatePath));

        var mode = File.GetUnixFileMode(privatePath);
        var groupOrOther =
            UnixFileMode.GroupRead
            | UnixFileMode.GroupWrite
            | UnixFileMode.GroupExecute
            | UnixFileMode.OtherRead
            | UnixFileMode.OtherWrite
            | UnixFileMode.OtherExecute;
        if ((mode & groupOrOther) != UnixFileMode.None)
        {
            report.Add("Warning: restrict VAPID private key access to its owner (0600)");
        }
    }

    private static void AppendStatusSummary(
        FanFanOptions options,
        IHostEnvironment environment,
        List<string> report
    )
    {
        report.Add(
            $"Configuration valid for {environment.EnvironmentName}. VAPID private key valid."
        );
        report.Add(options.Mail.IsConfigured ? "SMTP configured" : "Development email in API logs");
        var providers = options.Web.DeduplicatedOAuthProviders();
        report.Add(
            "OAuth providers: " + (providers.Count > 0 ? string.Join(", ", providers) : "none")
        );
        report.Add(
            options.Bot.NotificationsReady ? "Telegram delivery enabled" : "Telegram delivery off"
        );
        report.Add(options.Vk.NotificationsReady ? "VK delivery enabled" : "VK delivery off");
        report.Add(
            !string.IsNullOrWhiteSpace(options.FestEngine.WebhookSecret)
                ? "FestEngine webhook enabled"
                : "FestEngine webhook off"
        );
    }

    private static string ResolveConfigPath(string path, string baseDirectory) =>
        Path.IsPathRooted(path) ? path : Path.GetFullPath(Path.Combine(baseDirectory, path));
}
