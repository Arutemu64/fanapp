using System.Net;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using Ganss.Xss;

namespace FanFan.Api.Features.Notifications;

/// <summary>
/// Allowlist HTML sanitizer matching the Python nh3 configuration for notification bodies.
/// </summary>
public static partial class NotificationHtml
{
    private static readonly HtmlSanitizer BodySanitizer = CreateBodySanitizer();
    private static readonly HtmlSanitizer PlainTextSanitizer = CreatePlainTextSanitizer(
        expandLinks: false
    );
    private static readonly HtmlSanitizer VkTextSanitizer = CreatePlainTextSanitizer(
        expandLinks: true
    );

    [GeneratedRegex(
        @"<br\s*/?>",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex BrTagRegex();

    [GeneratedRegex(
        @"</p\s*>\s*<p(?:\s[^>]*)?>",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex ParagraphBreakRegex();

    [GeneratedRegex(
        @"</?p(?:\s[^>]*)?>",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex ParagraphTagRegex();

    public static string Sanitize(string input)
    {
        var normalized = BrTagRegex().Replace(input, "\n");
        normalized = ParagraphBreakRegex().Replace(normalized, "\n\n");
        normalized = ParagraphTagRegex().Replace(normalized, string.Empty);
        return BodySanitizer.Sanitize(normalized).Trim();
    }

    public static string ToPlainText(string html)
    {
        var normalized = BrTagRegex().Replace(html, "\n");
        return WebUtility.HtmlDecode(PlainTextSanitizer.Sanitize(normalized));
    }

    public static string ToVkText(string sanitizedHtml)
    {
        var normalized = BrTagRegex().Replace(sanitizedHtml, "\n");
        return WebUtility.HtmlDecode(VkTextSanitizer.Sanitize(normalized));
    }

    private static HtmlSanitizer CreateBodySanitizer()
    {
        var sanitizer = new HtmlSanitizer(
            new HtmlSanitizerOptions
            {
                AllowedTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                {
                    "b",
                    "strong",
                    "i",
                    "em",
                    "u",
                    "s",
                    "a",
                    "code",
                    "pre",
                    "blockquote",
                },
                AllowedAttributes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                {
                    "href",
                },
                AllowedSchemes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                {
                    "http",
                    "https",
                    "mailto",
                    "tg",
                },
                AllowedCssProperties = new HashSet<string>(StringComparer.OrdinalIgnoreCase),
                AllowedAtRules = new HashSet<AngleSharp.Css.Dom.CssRuleType>(),
            }
        )
        {
            KeepChildNodes = true,
        };
        sanitizer.RemovingTag += DropExecutableTagContent;
        sanitizer.PostProcessNode += static (_, e) =>
        {
            if (
                e.Node is IElement element
                && !element.TagName.Equals("A", StringComparison.OrdinalIgnoreCase)
                && element.HasAttribute("href")
            )
            {
                element.RemoveAttribute("href");
            }
        };
        return sanitizer;
    }

    private static HtmlSanitizer CreatePlainTextSanitizer(bool expandLinks)
    {
        var sanitizer = new HtmlSanitizer(
            new HtmlSanitizerOptions
            {
                AllowedTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase),
                AllowedAttributes = new HashSet<string>(StringComparer.OrdinalIgnoreCase),
                AllowedCssProperties = new HashSet<string>(StringComparer.OrdinalIgnoreCase),
                AllowedAtRules = new HashSet<AngleSharp.Css.Dom.CssRuleType>(),
            }
        )
        {
            KeepChildNodes = true,
        };
        sanitizer.RemovingTag += DropExecutableTagContent;
        if (expandLinks)
        {
            sanitizer.RemovingTag += static (_, e) =>
            {
                if (
                    e.Tag.TagName.Equals("A", StringComparison.OrdinalIgnoreCase)
                    && e.Tag.GetAttribute("href") is { Length: > 0 } href
                )
                {
                    var label = e.Tag.TextContent;
                    e.Tag.TextContent = string.Equals(label, href, StringComparison.Ordinal)
                        ? href
                        : $"{label} ({href})";
                }
            };
        }

        return sanitizer;
    }

    private static void DropExecutableTagContent(object? sender, RemovingTagEventArgs e)
    {
        if (
            e.Tag.TagName.Equals("SCRIPT", StringComparison.OrdinalIgnoreCase)
            || e.Tag.TagName.Equals("STYLE", StringComparison.OrdinalIgnoreCase)
        )
        {
            e.Tag.InnerHtml = string.Empty;
        }
    }
}
