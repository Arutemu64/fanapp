using System.Net;
using System.Text;
using System.Text.Json;
using FanFan.Api.Bootstrap;
using FanFan.Api.Configuration;
using Xunit;

namespace FanFan.Tests;

public sealed class SpaHostingTests
{
    [Fact]
    public void ShellExposesOnlyPublicSettingsAndEscapesHtmlAttributes()
    {
        const string template = """__FANFAN_ORIGIN__/og-image.png|__FANFAN_CLIENT__""";
        var options = new FanFanOptions();
        options.Web.PublicUrl = "https://event.example:8443/";
        options.Web.SecretKey = "private-web-key";
        options.Mail.Password = "private-mail-password";
        options.Client.Sentry.Environment = "\"><script>test</script>";
        options.Client.Sentry.TracesSampleRate = 0;
        options.Client.Umami.ScriptUrl = "https://analytics.example/script.js?a=1&b=2";
        options.Client.Umami.WebsiteId = "event";

        var html = Encoding.UTF8.GetString(SpaHosting.RenderShell(template, options));
        var parts = html.Split('|');
        Assert.Equal("https://event.example:8443/og-image.png", parts[0]);
        Assert.DoesNotContain('"', parts[1]);
        Assert.DoesNotContain('<', parts[1]);
        Assert.DoesNotContain("private-", html, StringComparison.Ordinal);
        using var settings = JsonDocument.Parse(WebUtility.HtmlDecode(parts[1]));
        var client = settings.RootElement;
        Assert.Equal("https://event.example:8443", client.GetProperty("siteUrl").GetString());
        var sentry = client.GetProperty("sentry");
        Assert.Equal(
            options.Client.Sentry.Environment,
            sentry.GetProperty("environment").GetString()
        );
        Assert.Equal(0, sentry.GetProperty("tracesSampleRate").GetDouble());
        var umami = client.GetProperty("umami");
        Assert.Equal(options.Client.Umami.ScriptUrl, umami.GetProperty("scriptUrl").GetString());
        Assert.Equal("event", umami.GetProperty("websiteId").GetString());
    }
}
