using Microsoft.Extensions.Options;
using MimeKit;

namespace FanFan.Api.Configuration;

public sealed class FanFanOptionsValidator(IHostEnvironment environment)
    : IValidateOptions<FanFanOptions>
{
    private static readonly HashSet<string> AllowedProviders = new(StringComparer.OrdinalIgnoreCase)
    {
        "telegram",
        "vk",
    };

    public ValidateOptionsResult Validate(string? name, FanFanOptions options)
    {
        var failures = new List<string>();

        if (!TimeZoneInfo.TryFindSystemTimeZoneById(options.Timezone, out var timeZone))
        {
            failures.Add($"Invalid IANA timezone '{options.Timezone}'.");
            timeZone = TimeZoneInfo.Utc;
        }

        ValidateWeb(options, failures);
        ValidateClient(options.Client, failures);
        ValidateIntegrations(options, failures);
        ValidateCrons(options.Scheduler, timeZone, failures);
        if (!environment.IsDevelopment())
        {
            ValidateDeployment(options, failures);
        }

        ValidateMail(options.Mail, failures);

        return failures.Count == 0
            ? ValidateOptionsResult.Success
            : ValidateOptionsResult.Fail(failures);
    }

    private static void ValidateDeployment(FanFanOptions options, List<string> failures)
    {
        if (!options.Web.CookieSecure)
        {
            failures.Add("Web:CookieSecure must be true outside Development.");
        }

        if (!IsValidKey(options.Web.SecretKey))
        {
            failures.Add("Web:SecretKey requires a random 64-character hexadecimal key.");
        }

        if (!IsValidKey(options.Altcha.HmacKey))
        {
            failures.Add("Altcha:HmacKey requires a random 64-character hexadecimal key.");
        }
        else if (
            string.Equals(
                options.Web.SecretKey,
                options.Altcha.HmacKey,
                StringComparison.OrdinalIgnoreCase
            )
        )
        {
            failures.Add("Web:SecretKey and Altcha:HmacKey must be different.");
        }

        if (!options.Mail.IsConfigured)
        {
            failures.Add(
                "Configure the Mail section outside Development to avoid logging login codes."
            );
        }
    }

    private static bool IsValidKey(string? key) =>
        key is { Length: 64 } && key.All(char.IsAsciiHexDigit) && key.Any(c => c != key[0]);

    private static void ValidateMail(MailOptions mail, List<string> failures)
    {
        if (mail.Timeout is < 1 or > 300)
        {
            failures.Add("Mail:Timeout must be between 1 and 300 seconds.");
        }

        if (
            !string.IsNullOrWhiteSpace(mail.Sender)
            && !MailboxAddress.TryParse(ParserOptions.Default, mail.Sender, out _)
        )
        {
            failures.Add("Mail:Sender must be a valid email address or 'Name <address>'.");
        }
    }

    private static void ValidateClient(ClientOptions client, List<string> failures)
    {
        var sentry = client.Sentry;
        if (!double.IsFinite(sentry.TracesSampleRate) || sentry.TracesSampleRate is < 0 or > 1)
        {
            failures.Add("Client:Sentry:TracesSampleRate must be between 0 and 1.");
        }
        if (
            sentry.Dsn.Length > 0
            && (
                !Uri.TryCreate(sentry.Dsn, UriKind.Absolute, out var dsn)
                || dsn.Scheme != Uri.UriSchemeHttps
                || dsn.UserInfo.Length == 0
                || dsn.UserInfo.Contains(':')
                || dsn.AbsolutePath == "/"
            )
        )
        {
            failures.Add("Client:Sentry:Dsn must be a public HTTPS DSN.");
        }

        var umami = client.Umami;
        if (
            string.IsNullOrWhiteSpace(umami.ScriptUrl) != string.IsNullOrWhiteSpace(umami.WebsiteId)
        )
        {
            failures.Add("Configure Client:Umami:ScriptUrl and Client:Umami:WebsiteId together.");
        }
        if (
            umami.ScriptUrl.Length > 0
            && (
                !Uri.TryCreate(umami.ScriptUrl, UriKind.Absolute, out var script)
                || script.Scheme != Uri.UriSchemeHttps
                || script.UserInfo.Length != 0
                || umami.ScriptUrl.Contains('\\')
            )
        )
        {
            failures.Add("Client:Umami:ScriptUrl must be an HTTPS URL without credentials.");
        }
    }

    private void ValidateWeb(FanFanOptions options, List<string> failures)
    {
        if (
            !Uri.TryCreate(options.Web.PublicUrl, UriKind.Absolute, out var publicUri)
            || (publicUri.Scheme != Uri.UriSchemeHttp && publicUri.Scheme != Uri.UriSchemeHttps)
        )
        {
            failures.Add("Web:PublicUrl must be an absolute http or https URL.");
        }
        else if (!environment.IsDevelopment() && publicUri.Scheme != Uri.UriSchemeHttps)
        {
            failures.Add("Web:PublicUrl must use HTTPS outside Development.");
        }
        else if (
            publicUri.UserInfo.Length != 0
            || publicUri.PathAndQuery != "/"
            || publicUri.Fragment.Length != 0
        )
        {
            failures.Add(
                "Web:PublicUrl must be an origin without credentials, path, query or fragment."
            );
        }

        if (options.Web.SessionTtlSeconds <= 0)
        {
            failures.Add("Web:SessionTtlSeconds must be positive.");
        }

        if (
            options.Web.SessionTouchThresholdSeconds <= 0
            || options.Web.SessionTouchThresholdSeconds >= options.Web.SessionTtlSeconds
        )
        {
            failures.Add(
                "Web:SessionTouchThresholdSeconds must be positive and less than Web:SessionTtlSeconds."
            );
        }

        foreach (
            var provider in options.Web.EnabledOAuthProviders.Where(p =>
                !string.IsNullOrWhiteSpace(p)
            )
        )
        {
            if (!AllowedProviders.Contains(provider.Trim()))
            {
                failures.Add($"Unsupported OAuth provider '{provider}'.");
            }
        }

        foreach (var proxy in options.Web.TrustedProxies.Where(p => !string.IsNullOrWhiteSpace(p)))
        {
            var trimmed = proxy.Trim();
            if (
                !System.Net.IPAddress.TryParse(trimmed, out _)
                && !System.Net.IPNetwork.TryParse(trimmed, out _)
            )
            {
                failures.Add(
                    $"Invalid Web:TrustedProxies entry '{proxy}'. Supply an IP address or CIDR network."
                );
            }
        }
    }

    private static void ValidateIntegrations(FanFanOptions options, List<string> failures)
    {
        var hasVkToken = !string.IsNullOrWhiteSpace(options.Vk.GroupToken);
        var hasVkGroup = options.Vk.GroupId is > 0;
        if (hasVkToken != hasVkGroup)
        {
            failures.Add("Configure Vk:GroupToken and Vk:GroupId together.");
        }

        var enabled = options.Web.DeduplicatedOAuthProviders();
        if (enabled.Contains("telegram", StringComparer.Ordinal) && !options.Bot.OAuthReady)
        {
            failures.Add("Telegram login requires Bot:ClientId and Bot:ClientSecret.");
        }

        if (enabled.Contains("vk", StringComparer.Ordinal) && !options.Vk.OAuthReady)
        {
            failures.Add("VK login requires Vk:ClientId and Vk:ClientSecret.");
        }

        if (
            !string.IsNullOrWhiteSpace(options.Scheduler.SyncTcloudCron)
            && !options.Tcloud.IsConfigured
        )
        {
            failures.Add("Scheduled ticket sync requires Tcloud:ApiKey.");
        }

        if (
            !string.IsNullOrWhiteSpace(options.Scheduler.SyncCosplay2Cron)
            && !options.Cosplay2.IsConfigured
        )
        {
            failures.Add("Scheduled cosplay sync requires Cosplay2 credentials.");
        }
    }

    private static void ValidateCrons(
        SchedulerOptions scheduler,
        TimeZoneInfo timeZone,
        List<string> failures
    )
    {
        ValidateCron("Scheduler:SyncTcloudCron", scheduler.SyncTcloudCron, timeZone, failures);
        ValidateCron("Scheduler:SyncCosplay2Cron", scheduler.SyncCosplay2Cron, timeZone, failures);
        ValidateCron(
            "Scheduler:NotificationRetentionCron",
            scheduler.NotificationRetentionCron,
            timeZone,
            failures
        );
        ValidateCron(
            "Scheduler:ExpiredStateRetentionCron",
            scheduler.ExpiredStateRetentionCron,
            timeZone,
            failures
        );
    }

    private static void ValidateCron(
        string key,
        string? raw,
        TimeZoneInfo timeZone,
        List<string> failures
    )
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return;
        }

        var trimmed = raw.Trim();
        var fields = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (fields.Length != 5 || !Wolverine.CronSchedule.TryParse(trimmed, timeZone, out _))
        {
            failures.Add($"{key} must be a valid five-field cron expression.");
        }
    }
}
