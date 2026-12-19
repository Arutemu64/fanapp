using Microsoft.Extensions.Options;
using MimeKit;
using Npgsql;

namespace FanFan.Api.Configuration;

public sealed class FanFanOptions
{
    public string Timezone { get; set; } = string.Empty;

    public WebOptions Web { get; set; } = new();

    public AltchaOptions Altcha { get; set; } = new();

    public PushOptions Push { get; set; } = new();

    public TelegramOptions Bot { get; set; } = new();

    public VkOptions Vk { get; set; } = new();

    public MailOptions Mail { get; set; } = new();

    public SchedulerOptions Scheduler { get; set; } = new();

    public TcloudOptions Tcloud { get; set; } = new();

    public Cosplay2Options Cosplay2 { get; set; } = new();

    public FestEngineOptions FestEngine { get; set; } = new();
}

public sealed class DatabaseOptions
{
    public string Host { get; set; } = "127.0.0.1";

    public int Port { get; set; } = 5432;

    public string User { get; set; } = "fanfan";

    public string Password { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string ApplicationName { get; set; } = "fanfan-api";

    public int PoolSize { get; set; } = 10;

    public int MaxOverflow { get; set; } = 10;

    public bool MigrateOnStartup { get; set; }

    public string BuildConnectionString()
    {
        var builder = new NpgsqlConnectionStringBuilder
        {
            Host = Host,
            Port = Port,
            Username = User,
            Password = Password,
            Database = Name,
            ApplicationName = ApplicationName,
            MaxPoolSize = checked(PoolSize + MaxOverflow),
        };
        return builder.ConnectionString;
    }
}

public sealed class WebOptions
{
    public string PublicUrl { get; set; } = string.Empty;

    public string SecretKey { get; set; } = string.Empty;

    public List<string> CorsAllowOrigins { get; set; } = [];

    public bool CookieSecure { get; set; }

    public int SessionTtlSeconds { get; set; }

    public int SessionTouchThresholdSeconds { get; set; }

    public List<string> EnabledOAuthProviders { get; set; } = [];

    public List<string> TrustedProxies { get; set; } = [];

    public string NormalizedPublicUrl() => PublicUrl.EndsWith('/') ? PublicUrl : PublicUrl + "/";

    public IReadOnlyList<string> DeduplicatedOAuthProviders()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var unique = new List<string>();
        foreach (var provider in EnabledOAuthProviders)
        {
            var trimmed = provider.Trim().ToLowerInvariant();
            if (trimmed.Length > 0 && seen.Add(trimmed))
            {
                unique.Add(trimmed);
            }
        }

        return unique;
    }

    public IReadOnlyList<string> GetCorsOrigins()
    {
        var explicitOrigins = CorsAllowOrigins
            .Where(origin => !string.IsNullOrWhiteSpace(origin))
            .Select(origin => origin.Trim().TrimEnd('/'))
            .ToArray();
        if (explicitOrigins.Length > 0)
        {
            return explicitOrigins;
        }

        var uri = new Uri(NormalizedPublicUrl());
        return [uri.GetLeftPart(UriPartial.Authority)];
    }
}

public sealed class AltchaOptions
{
    public string HmacKey { get; set; } = string.Empty;

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(HmacKey)
        && !string.Equals(
            HmacKey.Trim(),
            "replace-with-random-64-char-hex-string",
            StringComparison.Ordinal
        );
}

public sealed class PushOptions
{
    public string PrivateKeyPath { get; set; } = "secrets/private_key.pem";

    public string Subscriber { get; set; } = "your-email@example.com";
}

public sealed class TelegramOptions
{
    public string? Username { get; set; }

    public string ClientId { get; set; } = string.Empty;

    public string ClientSecret { get; set; } = string.Empty;

    public string Token { get; set; } = string.Empty;

    public bool OAuthReady =>
        !string.IsNullOrWhiteSpace(ClientId)
        && !string.IsNullOrWhiteSpace(ClientSecret)
        && !string.Equals(
            ClientSecret.Trim(),
            "replace-with-client-secret",
            StringComparison.Ordinal
        );

    public bool NotificationsReady =>
        !string.IsNullOrWhiteSpace(Token)
        && !string.Equals(
            Token.Trim(),
            "1234567890:replace-with-bot-token",
            StringComparison.Ordinal
        );
}

public sealed class VkOptions
{
    public string ClientId { get; set; } = string.Empty;

    public string ClientSecret { get; set; } = string.Empty;

    public string GroupToken { get; set; } = string.Empty;

    public int? GroupId { get; set; }

    public bool OAuthReady =>
        !string.IsNullOrWhiteSpace(ClientId)
        && !string.Equals(ClientId.Trim(), "your-vk-app-id", StringComparison.Ordinal)
        && !string.IsNullOrWhiteSpace(ClientSecret)
        && !string.Equals(ClientSecret.Trim(), "your-vk-protected-key", StringComparison.Ordinal);

    public bool NotificationsReady =>
        GroupId is > 0
        && !string.IsNullOrWhiteSpace(GroupToken)
        && !string.Equals(GroupToken.Trim(), "your-vk-group-token", StringComparison.Ordinal);
}

public sealed class MailOptions
{
    public string Host { get; set; } = string.Empty;

    public int Port { get; set; }

    public string Username { get; set; } = string.Empty;

    public string Password { get; set; } = string.Empty;

    public string Sender { get; set; } = string.Empty;

    public int Timeout { get; set; }

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(Host)
        && Port is >= 1 and <= 65535
        && !string.IsNullOrWhiteSpace(Username)
        && !string.IsNullOrWhiteSpace(Password)
        && !string.IsNullOrWhiteSpace(Sender);
}

public sealed class SchedulerOptions
{
    public string? SyncTcloudCron { get; set; }

    public string? SyncCosplay2Cron { get; set; }

    public string? NotificationRetentionCron { get; set; }

    public string? ExpiredStateRetentionCron { get; set; }
}

public sealed class TcloudOptions
{
    public string ApiKey { get; set; } = string.Empty;

    public string WebhookSecret { get; set; } = string.Empty;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(ApiKey);
}

public sealed class Cosplay2Options
{
    public string EventId { get; set; } = string.Empty;

    public string Subdomain { get; set; } = string.Empty;

    public string ApiKey { get; set; } = string.Empty;

    public string ApiSecret { get; set; } = string.Empty;

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(EventId)
        && !string.IsNullOrWhiteSpace(Subdomain)
        && !string.IsNullOrWhiteSpace(ApiKey)
        && !string.IsNullOrWhiteSpace(ApiSecret);
}

public sealed class FestEngineOptions
{
    public string WebhookSecret { get; set; } = string.Empty;
}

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
