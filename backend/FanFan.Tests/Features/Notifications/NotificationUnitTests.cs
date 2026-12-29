using System.Buffers.Text;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FanFan.Api.Configuration;
using FanFan.Api.Data;
using FanFan.Api.Features.Notifications;
using FanFan.Api.Features.Settings;
using FanFan.Api.Integrations.Messaging;
using FanFan.Api.Integrations.Push;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace FanFan.Tests;

public sealed class NotificationUnitTests
{
    [Fact]
    public void HtmlSanitizerAllowsSafeMarkupAndStripsDangerousContent()
    {
        var raw =
            "<p>Привет, <b>мир</b>!</p><p>См. <a href=\"https://example.com\" onclick=\"alert(1)\">ссылку</a></p>"
            + "<script>alert('xss')</script><style>.x{color:red}</style>"
            + "<a href=\"ja\tva script:alert(1)\">bad</a><img src=x onerror=alert(1)>";

        var sanitized = NotificationHtml.Sanitize(raw);

        Assert.Contains("<b>мир</b>", sanitized, StringComparison.Ordinal);
        Assert.Contains(
            "<a href=\"https://example.com\">ссылку</a>",
            sanitized,
            StringComparison.Ordinal
        );
        Assert.Contains("<a>bad</a>", sanitized, StringComparison.Ordinal);
        Assert.DoesNotContain("script", sanitized, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("onclick", sanitized, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("onerror", sanitized, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("<img", sanitized, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("color:red", sanitized, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("<p>Код</p><pre>a  b</pre>", "Код<pre>a  b</pre>")]
    [InlineData("<b>Встреча", "<b>Встреча</b>")]
    [InlineData("Встреча</b>", "Встреча")]
    [InlineData("<b><i>Привет", "<b><i>Привет</i></b>")]
    [InlineData("<b><i>Привет</b> мир</i>", "<b><i>Привет</i></b><i> мир</i>")]
    [InlineData("</b><i>ok</i></b>", "<i>ok</i>")]
    [InlineData(
        "<a href=\"https://example.com\">ссылка",
        "<a href=\"https://example.com\">ссылка</a>"
    )]
    [InlineData(
        "<script>if (1 < 2) alert(1)</script><a href=\"https://example.com/?a=1>2\" data-x=\"1\"><b href=\"https://bad.example\">ссылка</b></a>",
        "<a href=\"https://example.com/?a=1&gt;2\"><b>ссылка</b></a>"
    )]
    public void HtmlSanitizerBalancesUnmatchedAndMisnestedTags(string raw, string expected)
    {
        Assert.Equal(expected, NotificationHtml.Sanitize(raw));
    }

    [Theory]
    [InlineData("localhost")]
    [InlineData("sub.localhost")]
    [InlineData("127.0.0.1")]
    [InlineData("169.254.169.254")]
    [InlineData("10.0.0.5")]
    [InlineData("[::1]")]
    public async Task ConnectToPublicAddressRejectsNonPublicTargets(string host)
    {
        using var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            ConnectCallback = WebPushClient.ConnectToPublicAddressAsync,
        };
        using var http = new HttpClient(handler);

        var ex = await Assert.ThrowsAsync<HttpRequestException>(async () =>
            await http.GetAsync($"https://{host}/push")
        );
        Assert.IsType<UserNotReachableException>(ex.InnerException);
    }

    [Fact]
    public async Task ResolveCheckedPublicAddressesReturnsLiteralPublicIp()
    {
        var addresses = await WebPushClient.ResolveCheckedPublicAddressesAsync(
            "93.184.216.34",
            CancellationToken.None
        );
        Assert.Equal([IPAddress.Parse("93.184.216.34")], addresses);
    }

    [Fact]
    public void PlainAndVkTextExpandLinksAndDecodeEntities()
    {
        const string html =
            "Откройте <a href=\"https://fan.example/a\">программу</a> и <a href=\"https://fan.example/b\">https://fan.example/b</a> &amp; приходите!<br>Ждём.";

        var plain = NotificationHtml.ToPlainText(html);
        var vk = NotificationHtml.ToVkText(html);

        Assert.Equal("Откройте программу и https://fan.example/b & приходите!\nЖдём.", plain);
        Assert.Equal(
            "Откройте программу (https://fan.example/a) и https://fan.example/b & приходите!\nЖдём.",
            vk
        );
    }

    [Theory]
    [InlineData(1, "1 балл")]
    [InlineData(2, "2 балла")]
    [InlineData(4, "4 балла")]
    [InlineData(5, "5 баллов")]
    [InlineData(11, "11 баллов")]
    [InlineData(14, "14 баллов")]
    [InlineData(21, "21 балл")]
    [InlineData(22, "22 балла")]
    [InlineData(105, "105 баллов")]
    public void FormatPointsFollowsRussianPlurals(int amount, string expected)
    {
        Assert.Equal(expected, NotificationFormatting.FormatPoints(amount));
    }

    [Fact]
    public void DeterministicUuidV5MatchesRfc9562()
    {
        var mailingId = Guid.Parse("01950000-0000-7000-8000-000000000001");
        var userId = Guid.Parse("01950000-0000-7000-8000-000000000002");

        var first = NotificationFormatting.NotificationIdForMailing(mailingId, userId);
        var second = NotificationFormatting.NotificationIdForMailing(mailingId, userId);
        var other = NotificationFormatting.ScheduleNotificationIdFor(mailingId, userId, "editor");

        Assert.Equal(first, second);
        Assert.Equal(5, first.Version);
        Assert.NotEqual(first, other);
        Assert.Equal(5, other.Version);
    }

    private sealed class CapturingHandler : HttpMessageHandler
    {
        public HttpRequestMessage? LastRequest { get; private set; }

        public byte[] LastBody { get; private set; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            LastRequest = request;
            LastBody = request.Content is null
                ? []
                : await request.Content.ReadAsByteArrayAsync(cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.Created);
        }
    }

    [Fact]
    public async Task WebPushClientSendsAes128GcmWithValidVapidHeaders()
    {
        using var ua = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var uaParams = ua.ExportParameters(includePrivateParameters: false);
        var uaPoint = new byte[65];
        uaPoint[0] = 0x04;
        uaParams.Q.X!.CopyTo(uaPoint, 1);
        uaParams.Q.Y!.CopyTo(uaPoint, 33);
        var auth = RandomNumberGenerator.GetBytes(16);

        using var vapidKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var directory = Directory.CreateTempSubdirectory();
        using var handler = new CapturingHandler();
        using var http = new HttpClient(handler);
        string? publicKey;
        try
        {
            var environment = Host.CreateEmptyApplicationBuilder(
                new HostApplicationBuilderSettings { ContentRootPath = directory.FullName }
            ).Environment;
            var options = new FanFanOptions();
            options.Push.PrivateKeyPath = "vapid.pem";
            options.Push.Subscriber = "ops@example.org";
            await File.WriteAllTextAsync(
                Path.Combine(directory.FullName, options.Push.PrivateKeyPath),
                vapidKey.ExportPkcs8PrivateKeyPem()
            );
            publicKey = PublicDeploymentBuilder
                .Build(options, directory.FullName)
                .Notifications.VapidPublicKey;
            Assert.NotNull(publicKey);
            var pushClient = new WebPushClient(
                http,
                Options.Create(options),
                environment,
                NullLogger<WebPushClient>.Instance
            );
            var subscription = new WebPushSubscriptionData(
                "https://fcm.googleapis.com/fcm/send/test-endpoint",
                Base64Url.EncodeToString(uaPoint),
                Base64Url.EncodeToString(auth)
            );
            var result = await pushClient.SendAsync(
                subscription,
                new { web_push = 8030, notification = new { title = "Тест" } },
                600,
                "high",
                "schedule",
                CancellationToken.None
            );
            Assert.Equal(201, result.StatusCode);
        }
        finally
        {
            directory.Delete(recursive: true);
        }

        Assert.NotNull(handler.LastRequest);
        Assert.NotEmpty(handler.LastBody);
        Assert.Contains(
            "aes128gcm",
            handler.LastRequest!.Content!.Headers.ContentEncoding,
            StringComparer.Ordinal
        );
        Assert.Equal("600", handler.LastRequest.Headers.GetValues("TTL").Single());
        Assert.Equal("high", handler.LastRequest.Headers.GetValues("Urgency").Single());
        Assert.Equal("schedule", handler.LastRequest.Headers.GetValues("Topic").Single());

        var authHeader = handler.LastRequest.Headers.Authorization!;
        Assert.Equal("vapid", authHeader.Scheme);
        Assert.Contains("k=" + publicKey, authHeader.Parameter, StringComparison.Ordinal);
        var token = authHeader
            .Parameter!.Split(',')
            .Select(p => p.Trim())
            .Single(p => p.StartsWith("t=", StringComparison.Ordinal))[2..];
        var parts = token.Split('.');
        Assert.Equal(3, parts.Length);
        var signingInput = Encoding.ASCII.GetBytes($"{parts[0]}.{parts[1]}");
        var signature = Base64Url.DecodeFromChars(parts[2]);
        Assert.True(
            vapidKey.VerifyData(
                signingInput,
                signature,
                HashAlgorithmName.SHA256,
                DSASignatureFormat.IeeeP1363FixedFieldConcatenation
            )
        );

        using var claims = JsonDocument.Parse(Base64Url.DecodeFromChars(parts[1]));
        Assert.Equal(
            "https://fcm.googleapis.com",
            claims.RootElement.GetProperty("aud").GetString()
        );
        Assert.Equal("mailto:ops@example.org", claims.RootElement.GetProperty("sub").GetString());
    }

    [Theory]
    [InlineData("https://fcm.googleapis.com/fcm/send/abc", true)]
    [InlineData("https://web.push.apple.com/QAbc", true)]
    [InlineData("http://fcm.googleapis.com/fcm/send/abc", false)]
    [InlineData("https://localhost/push", false)]
    [InlineData("https://127.0.0.1/push", false)]
    [InlineData("https://169.254.169.254/latest/meta-data/", false)]
    [InlineData("https://10.0.0.5/push", false)]
    [InlineData("https://[::1]/push", false)]
    [InlineData("not-a-url", false)]
    public void PushEndpointSyntaxGuardBlocksSsrfTargets(string endpoint, bool expected)
    {
        Assert.Equal(expected, WebPushClient.IsSafeEndpointSyntax(endpoint, out _));
    }

    [Fact]
    public void ScheduleNotificationBodiesHtmlEncodeTitles()
    {
        var current = new ScheduleEntryEntity
        {
            Type = ScheduleEntryType.Event,
            Number = 1,
            Title = "A <B> & \"C\"",
        };
        var next = new ScheduleEntryEntity
        {
            Type = ScheduleEntryType.Event,
            Number = 2,
            Title = "<i>X</i>",
        };

        var announcement = NotificationHtml.Sanitize(
            ScheduleChangeNotifications.FormatGlobalAnnouncement(current, next)
        );
        var started = NotificationHtml.Sanitize(
            ScheduleChangeNotifications.FormatSubscriptionBody("started", current, null, null, null)
        );
        var changed = NotificationHtml.Sanitize(
            ScheduleChangeNotifications.FormatSubscriptionBody(
                "changed",
                current,
                1,
                5,
                "Выступление «A <B>» перенесено"
            )
        );

        Assert.Equal(
            "<b>Сейчас:</b> №001 <b>A &lt;B&gt; &amp; \"C\"</b>\n<b>Затем:</b> №002 &lt;i&gt;X&lt;/i&gt;",
            announcement
        );
        Assert.Equal("<b>Выступление №001 «A &lt;B&gt; &amp; \"C\"» началось</b>", started);
        Assert.Equal(
            "Выступление «A &lt;B&gt;» перенесено\nДо него осталось <b>1 выступление</b>, примерно 5 минут",
            changed
        );
    }

    [Theory]
    [InlineData(5, 0, 0, false)]
    [InlineData(5, 1, null, true)]
    [InlineData(5, 2, 9999, true)]
    [InlineData(5, 3, null, false)]
    [InlineData(5, 3, 300, true)]
    [InlineData(5, 3, 301, false)]
    public void ReminderDueMatchesPythonRule(
        int leadMinutes,
        int positionsAhead,
        int? secondsAhead,
        bool expected
    )
    {
        Assert.Equal(
            expected,
            ScheduleChangeNotifications.IsReminderDue(leadMinutes, positionsAhead, secondsAhead)
        );
    }

    [Theory]
    [InlineData(30, 1)]
    [InlineData(540, 9)]
    [InlineData(541, 10)]
    [InlineData(601, 15)]
    [InlineData(900, 15)]
    public void WaitMinutesRoundsUpToFiveMinuteStepsFromTenMinutes(int seconds, int expectedMinutes)
    {
        Assert.Equal(expectedMinutes, ScheduleChangeNotifications.RoundWaitMinutes(seconds));
    }
}
