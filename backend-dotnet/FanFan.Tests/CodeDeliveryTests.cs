using System.Net;
using System.Net.Sockets;
using System.Text;
using FanFan.Api.Common;
using FanFan.Api.Configuration;
using FanFan.Api.Features.Auth;
using MailKit.Security;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MimeKit;
using Xunit;

namespace FanFan.Tests;

public sealed class CodeDeliveryTests
{
    [Fact]
    public void BuildMessageUsesDefaultSenderNameForBareAddress()
    {
        var mail = CreateMailOptions(sender: "fan@example.org");
        using var message = CodeDelivery.BuildMessage(
            "user@example.org",
            "Алиса",
            "123456",
            confirmation: false,
            mail
        );

        var from = Assert.Single(message.From.Mailboxes);
        Assert.Equal("ФАН ФАН", from.Name);
        Assert.Equal("fan@example.org", from.Address);
        Assert.EndsWith("@example.org", message.MessageId, StringComparison.Ordinal);
        Assert.Equal("auto-generated", message.Headers["Auto-Submitted"]);
    }

    [Fact]
    public void BuildMessagePreservesExplicitSenderDisplayName()
    {
        var mail = CreateMailOptions(sender: "Fan <noreply@fanfan.example>");
        using var message = CodeDelivery.BuildMessage(
            "user@example.org",
            "Алиса",
            "654321",
            confirmation: true,
            mail
        );

        var from = Assert.Single(message.From.Mailboxes);
        Assert.Equal("Fan", from.Name);
        Assert.Equal("noreply@fanfan.example", from.Address);
        Assert.EndsWith("@fanfan.example", message.MessageId, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildMessageKeepsCodeInSubjectAndOrdersPlainTextBeforeHtml()
    {
        var mail = CreateMailOptions(sender: "fan@example.org");
        using var message = CodeDelivery.BuildMessage(
            "user@example.org",
            "<script>alert(1)</script>",
            "482910",
            confirmation: false,
            mail
        );

        Assert.Equal("482910\u00A0— код входа в ФАН ФАН", message.Subject);
        var alternative = Assert.IsType<MultipartAlternative>(message.Body);
        Assert.Equal(2, alternative.Count);
        var plain = Assert.IsType<TextPart>(alternative[0]);
        var html = Assert.IsType<TextPart>(alternative[1]);
        Assert.True(plain.IsPlain);
        Assert.True(html.IsHtml);
        Assert.Contains("482910", plain.Text, StringComparison.Ordinal);
        Assert.Contains("482910", html.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("<script>", html.Text, StringComparison.Ordinal);
        Assert.Contains(
            "&lt;script&gt;alert(1)&lt;/script&gt;",
            html.Text,
            StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData(465, SecureSocketOptions.SslOnConnect)]
    [InlineData(587, SecureSocketOptions.StartTls)]
    [InlineData(2525, SecureSocketOptions.StartTls)]
    public void ResolveSocketOptionsEnforcesStrictTls(int port, SecureSocketOptions expected)
    {
        var mail = CreateMailOptions(sender: "fan@example.org", port: port);
        Assert.Equal(expected, CodeDelivery.ResolveSocketOptions(mail));
    }

    [Fact]
    public async Task SendAsyncRefusesPlaintextDowngradeAndLogsWithoutSecrets()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var sawAuthOrMail = false;

        var serverTask = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            await using var stream = client.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
            await using var writer = new StreamWriter(stream, Encoding.ASCII, leaveOpen: true)
            {
                NewLine = "\r\n",
                AutoFlush = true,
            };

            await writer.WriteLineAsync("220 loopback ESMTP");
            while (await reader.ReadLineAsync() is { } line)
            {
                if (line.StartsWith("EHLO", StringComparison.OrdinalIgnoreCase))
                {
                    await writer.WriteLineAsync("250-loopback");
                    await writer.WriteLineAsync("250 AUTH PLAIN");
                }
                else if (
                    line.StartsWith("AUTH", StringComparison.OrdinalIgnoreCase)
                    || line.StartsWith("MAIL", StringComparison.OrdinalIgnoreCase)
                )
                {
                    sawAuthOrMail = true;
                    await writer.WriteLineAsync("503 TLS required");
                    break;
                }
                else
                {
                    await writer.WriteLineAsync("221 Bye");
                    break;
                }
            }
        });

        var mail = CreateMailOptions(
            sender: "fan@example.org",
            host: "127.0.0.1",
            port: port,
            password: "super-secret-smtp-password"
        );
        var logger = new CapturingLogger<CodeDelivery>();
        var delivery = new CodeDelivery(
            Options.Create(new FanFanOptions { Mail = mail }),
            new FakeWebHostEnvironment(Environments.Production),
            logger
        );

        const string otpCode = "739104";
        const string recipient = "secret-user@example.org";
        var error = await Assert.ThrowsAsync<UpstreamServiceException>(() =>
            delivery.SendAsync(
                recipient,
                "Алиса",
                otpCode,
                confirmation: false,
                CancellationToken.None
            )
        );

        await serverTask;

        Assert.Equal(ErrorCodes.EmailDeliveryFailed, error.Code);
        Assert.False(sawAuthOrMail);

        var entry = Assert.Single(logger.Entries, e => e.Level == LogLevel.Warning);
        Assert.Null(entry.Exception);
        Assert.Contains("127.0.0.1", entry.Message, StringComparison.Ordinal);
        Assert.Contains(
            port.ToString(System.Globalization.CultureInfo.InvariantCulture),
            entry.Message,
            StringComparison.Ordinal
        );
        Assert.Contains(nameof(NotSupportedException), entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(otpCode, entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(recipient, entry.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(mail.Password, entry.Message, StringComparison.Ordinal);
        foreach (var (_, value) in entry.State)
        {
            Assert.False(value is Exception);
            var text = value?.ToString() ?? string.Empty;
            Assert.DoesNotContain(otpCode, text, StringComparison.Ordinal);
            Assert.DoesNotContain(recipient, text, StringComparison.Ordinal);
            Assert.DoesNotContain(mail.Password, text, StringComparison.Ordinal);
        }
    }

    private static MailOptions CreateMailOptions(
        string sender,
        string host = "smtp.example.org",
        int port = 587,
        string password = "smtp-password"
    ) =>
        new()
        {
            Host = host,
            Port = port,
            Username = "mailer",
            Password = password,
            Sender = sender,
            Timeout = 5,
        };

    private sealed class CapturingLogger<T> : ILogger<T>
    {
        public List<(
            LogLevel Level,
            string Message,
            Exception? Exception,
            IReadOnlyList<KeyValuePair<string, object?>> State
        )> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter
        )
        {
            var properties = state is IEnumerable<KeyValuePair<string, object?>> pairs
                ? pairs.ToArray()
                : [];
            Entries.Add((logLevel, formatter(state, exception), exception, properties));
        }
    }

    private sealed class FakeWebHostEnvironment(string environmentName) : IWebHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "FanFan.Tests";
        public string WebRootPath { get; set; } = string.Empty;
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string ContentRootPath { get; set; } = string.Empty;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
