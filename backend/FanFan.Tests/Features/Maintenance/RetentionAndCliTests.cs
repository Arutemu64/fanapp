using System.Security.Cryptography;
using FanFan.Api.Cli;
using FanFan.Api.Configuration;
using FanFan.Api.Data;
using FanFan.Api.Features.Notifications;
using FanFan.Api.Features.Realtime;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Xunit;

namespace FanFan.Tests;

public sealed class RetentionAndCliTests(PostgresFixture database)
{
    private sealed class StubHostEnvironment(string name, string contentRoot) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "FanFan.Tests";
        public string ContentRootPath { get; set; } = contentRoot;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CreateUserAcceptsBothOptionFormsAndLiteralPasswords(bool equals)
    {
        await using var app = await database.CreateAppAsync();
        string[] options = equals
            ? ["--role=volunteer", "--password=@literal-secret-long"]
            : ["--role", "volunteer", "--password", "@literal-secret-long"];
        using var output = new StringWriter();
        var exit = await OperatorCli.RunAsync(
            app.Services,
            ["users", "create", "CliVolunteer", "cli@example.org", .. options],
            input: TextReader.Null,
            output: output
        );
        Assert.Equal(0, exit);
        Assert.Contains("(volunteer)", output.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("literal-secret", output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void DoctorHelpAndUsageErrorsDoNotRequireConfiguration()
    {
        var config = new ConfigurationBuilder().Build();
        var environment = new StubHostEnvironment(Environments.Production, ".");
        using var output = new StringWriter();
        using var error = new StringWriter();
        Assert.Equal(
            0,
            OperatorCli.RunStandalone(config, environment, ["doctor", "--help"], output, error)
        );
        Assert.Contains("--production", output.ToString(), StringComparison.Ordinal);
        Assert.Empty(error.ToString());
        Assert.Equal(
            2,
            OperatorCli.RunStandalone(
                config,
                environment,
                ["doctor", "--secrets-dir"],
                output,
                error
            )
        );
        Assert.Contains("--secrets-dir", error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task PurgeExpiredStateRemovesOnlyExpiredRowsAcrossAllFourTables()
    {
        await using var app = await database.CreateAppAsync();
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        var clock = scope.ServiceProvider.GetRequiredService<TimeProvider>();
        var now = clock.GetUtcNow();

        var user = new UserEntity { Username = $"ret_{Guid.NewGuid():N}"[..16] };
        db.Users.Add(user);
        await db.SaveChangesAsync();

        var expiredSession = new AuthSessionEntity
        {
            UserId = user.Id,
            TokenHash = "expired_" + Guid.NewGuid().ToString("N"),
            ExpiresAt = now.AddMinutes(-5),
        };
        var activeSession = new AuthSessionEntity
        {
            UserId = user.Id,
            TokenHash = "active_" + Guid.NewGuid().ToString("N"),
            ExpiresAt = now.AddDays(1),
        };
        var expiredCode = new AuthCodeEntity
        {
            Purpose = "login",
            Subject = "expired_" + Guid.NewGuid().ToString("N"),
            CodeHash = "hash",
            Value = "expired@example.com",
            ExpiresAt = now.AddMinutes(-1),
        };
        var expiredLimit = new RateLimitEntity
        {
            Key = "expired_rl_" + Guid.NewGuid().ToString("N"),
            Hits = 3,
            ExpiresAt = now.AddMinutes(-1),
        };
        var activeLimit = new RateLimitEntity
        {
            Key = "active_rl_" + Guid.NewGuid().ToString("N"),
            Hits = 1,
            ExpiresAt = now.AddMinutes(10),
        };
        var expiredCooldown = new CooldownEntity
        {
            Key = "expired_cd_" + Guid.NewGuid().ToString("N"),
            Token = "t1",
            ExpiresAt = now.AddMinutes(-1),
        };
        var activeCooldown = new CooldownEntity
        {
            Key = "active_cd_" + Guid.NewGuid().ToString("N"),
            Token = "t2",
            ExpiresAt = now.AddMinutes(10),
        };

        db.AuthSessions.AddRange(expiredSession, activeSession);
        db.AuthCodes.Add(expiredCode);
        db.RateLimits.AddRange(expiredLimit, activeLimit);
        db.Cooldowns.AddRange(expiredCooldown, activeCooldown);
        await db.SaveChangesAsync();

        await RemoveExpiredCodesHandler.Handle(
            new RemoveExpiredCodes(),
            db,
            clock,
            CancellationToken.None
        );

        Assert.False(await db.AuthSessions.AnyAsync(s => s.TokenHash == expiredSession.TokenHash));
        Assert.True(await db.AuthSessions.AnyAsync(s => s.TokenHash == activeSession.TokenHash));
        Assert.False(
            await db.AuthCodes.AnyAsync(c =>
                c.Purpose == expiredCode.Purpose && c.Subject == expiredCode.Subject
            )
        );
        Assert.False(await db.RateLimits.AnyAsync(r => r.Key == expiredLimit.Key));
        Assert.True(await db.RateLimits.AnyAsync(r => r.Key == activeLimit.Key));
        Assert.False(await db.Cooldowns.AnyAsync(c => c.Key == expiredCooldown.Key));
        Assert.True(await db.Cooldowns.AnyAsync(c => c.Key == activeCooldown.Key));
    }

    [Fact]
    public async Task PurgeNotificationsDeletesOnlyExpiredNotifications()
    {
        await using var app = await database.CreateAppAsync();
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        var clock = scope.ServiceProvider.GetRequiredService<TimeProvider>();
        var logger = scope.ServiceProvider.GetRequiredService<ILogger<PurgeNotifications>>();
        var now = clock.GetUtcNow();

        var user = new UserEntity { Username = $"ntf_{Guid.NewGuid():N}"[..16] };
        db.Users.Add(user);
        await db.SaveChangesAsync();

        var oldNotification = new NotificationEntity
        {
            Id = Guid.CreateVersion7(),
            UserId = user.Id,
            Title = "Old",
            Body = "Old body",
            Type = NotificationType.Default,
            CreatedAt = now.AddDays(-PurgeNotificationsHandler.RetentionDays - 1),
            UpdatedAt = now.AddDays(-PurgeNotificationsHandler.RetentionDays - 1),
        };
        var recentNotification = new NotificationEntity
        {
            Id = Guid.CreateVersion7(),
            UserId = user.Id,
            Title = "Fresh",
            Body = "Fresh body",
            Type = NotificationType.Default,
            CreatedAt = now.AddDays(-2),
            UpdatedAt = now.AddDays(-2),
        };
        db.Notifications.AddRange(oldNotification, recentNotification);
        await db.SaveChangesAsync();

        await PurgeNotificationsHandler.Handle(
            new PurgeNotifications(),
            db,
            clock,
            logger,
            CancellationToken.None
        );

        Assert.False(await db.Notifications.AnyAsync(n => n.Id == oldNotification.Id));
        Assert.True(await db.Notifications.AnyAsync(n => n.Id == recentNotification.Id));
    }

    [Fact]
    public async Task DemoSeedCommandIsIdempotentAndOpensVoting()
    {
        await using var app = await database.CreateAppAsync();

        using var stdout = new StringWriter();
        using var stderr = new StringWriter();

        var firstExit = await OperatorCli.RunAsync(
            app.Services,
            ["demo", "seed"],
            output: stdout,
            error: stderr
        );
        var secondExit = await OperatorCli.RunAsync(
            app.Services,
            ["demo", "seed"],
            output: stdout,
            error: stderr
        );

        Assert.Equal(0, firstExit);
        Assert.Equal(0, secondExit);

        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        Assert.Equal(17, await db.ScheduleEntries.CountAsync());
        Assert.Equal(3, await db.Nominations.CountAsync(n => n.Cosplay2Id >= 900_000));
        Assert.Equal(10, await db.Participants.CountAsync(p => p.Cosplay2Id >= 901_000));

        var settings = await db.FestivalSettings.SingleAsync();
        Assert.NotNull(settings.VotingStartsAt);
        Assert.NotNull(settings.VotingEndsAt);
        Assert.True(settings.VotingEndsAt > settings.VotingStartsAt);
    }

    [Fact]
    public void GenerateVapidAndDoctorValidateConfigurationWithoutOverwriting()
    {
        var tempDir = Path.Combine(
            Path.GetTempPath(),
            "fanfan-vapid-" + Guid.NewGuid().ToString("N")
        );
        try
        {
            var generatedKey = OperatorCli.WriteVapidKey(tempDir);
            Assert.NotEmpty(generatedKey);
            Assert.True(File.Exists(Path.Combine(tempDir, OperatorCli.VapidPrivateKeyFileName)));
            Assert.Single(Directory.GetFiles(tempDir));
            Assert.Throws<InvalidOperationException>(() => OperatorCli.WriteVapidKey(tempDir));

            var config = new ConfigurationBuilder()
                .AddJsonFile("appsettings.json")
                .AddInMemoryCollection(
                    new Dictionary<string, string?>(StringComparer.Ordinal)
                    {
                        ["Database:Host"] = "127.0.0.1",
                        ["Database:Port"] = "5432",
                        ["Database:Name"] = "fanfan",
                        ["Database:Password"] = "secret-password-value",
                        ["Web:PublicUrl"] = "https://fanfan.example.org/",
                        ["Web:SecretKey"] = RandomNumberGenerator.GetHexString(64),
                        ["Altcha:HmacKey"] = RandomNumberGenerator.GetHexString(64),
                        ["Mail:Host"] = "smtp.example.org",
                        ["Mail:Port"] = "587",
                        ["Mail:Username"] = "mailer",
                        ["Mail:Password"] = "mail-secret",
                        ["Mail:Sender"] = "FanFan <no-reply@example.org>",
                        ["Push:Subscriber"] = "admin@example.org",
                        ["FestEngine:WebhookSecret"] = "whsec_MfKQ9r8GKYqrTwjUPD8ILPZIo2LaLaSw", // gitleaks:allow
                    }
                )
                .Build();

            var prodEnv = new StubHostEnvironment(Environments.Production, tempDir);
            var report = OperatorCli.RunDoctorChecks(config, prodEnv, production: true, tempDir);
            var joined = string.Join('\n', report);
            Assert.Contains("VAPID private key valid", joined, StringComparison.Ordinal);
            Assert.Contains("SMTP configured", joined, StringComparison.Ordinal);
            Assert.Contains("FestEngine webhook enabled", joined, StringComparison.Ordinal);
            Assert.DoesNotContain("secret-password-value", joined, StringComparison.Ordinal);
            Assert.DoesNotContain("mail-secret", joined, StringComparison.Ordinal);

            config["Database:PoolSize"] = "0";
            var invalidPool = Assert.Throws<InvalidOperationException>(() =>
                OperatorCli.RunDoctorChecks(config, prodEnv, production: true, tempDir)
            );
            Assert.Contains("Database:PoolSize", invalidPool.Message, StringComparison.Ordinal);
            config["Database:PoolSize"] = "10";

            var originalKey = config["Altcha:HmacKey"];
            config["Altcha:HmacKey"] = config["Web:SecretKey"]!.ToLowerInvariant();
            var reused = Assert.Throws<InvalidOperationException>(() =>
                OperatorCli.RunDoctorChecks(config, prodEnv, production: true, tempDir)
            );
            Assert.Contains("must be different", reused.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(
                config["Web:SecretKey"]!,
                reused.Message,
                StringComparison.OrdinalIgnoreCase
            );
            config["Altcha:HmacKey"] = originalKey;

            var devEnv = new StubHostEnvironment(Environments.Development, tempDir);
            Assert.Throws<InvalidOperationException>(() =>
                OperatorCli.RunDoctorChecks(config, devEnv, production: true, tempDir)
            );

            using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var publicOnlyDir = Path.Combine(tempDir, "public-only");
            Directory.CreateDirectory(publicOnlyDir);
            File.WriteAllText(
                Path.Combine(publicOnlyDir, OperatorCli.VapidPrivateKeyFileName),
                ecdsa.ExportSubjectPublicKeyInfoPem()
            );
            Assert.Throws<CryptographicException>(() =>
                OperatorCli.RunDoctorChecks(config, prodEnv, production: true, publicOnlyDir)
            );
            Assert.Null(
                VapidKeyReader.TryLoadPublicKey(
                    new PushOptions { PrivateKeyPath = OperatorCli.VapidPrivateKeyFileName },
                    publicOnlyDir
                )
            );
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }
}
