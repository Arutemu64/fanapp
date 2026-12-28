using Npgsql;

namespace FanFan.Api.Configuration;

public sealed class FanFanOptions
{
    public string Timezone { get; set; } = string.Empty;

    public ClientOptions Client { get; set; } = new();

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

public sealed class ClientOptions
{
    public ClientSentryOptions Sentry { get; set; } = new();

    public ClientUmamiOptions Umami { get; set; } = new();
}

public sealed class ClientSentryOptions
{
    public string Dsn { get; set; } = string.Empty;

    public string Environment { get; set; } = "production";

    public double TracesSampleRate { get; set; } = 0.1;
}

public sealed class ClientUmamiOptions
{
    public string ScriptUrl { get; set; } = string.Empty;

    public string WebsiteId { get; set; } = string.Empty;
}
