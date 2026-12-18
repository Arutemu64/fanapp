using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace FanFan.Api.Features.Notifications;

/// <summary>
/// Allowlist HTML sanitizer matching the Python nh3 configuration for notification bodies.
/// </summary>
public static partial class NotificationHtml
{
    private static readonly HashSet<string> AllowedTags = new(StringComparer.OrdinalIgnoreCase)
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
    };

    private static readonly HashSet<string> DropContentTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "script",
        "style",
    };

    private static readonly HashSet<string> AllowedSchemes = new(StringComparer.OrdinalIgnoreCase)
    {
        "http",
        "https",
        "mailto",
        "tg",
    };

    [GeneratedRegex(
        @"<br\s*/?>",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex BrTagRegex();

    [GeneratedRegex(
        @"</p\s*>\s*<p[^>]*>",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex ParagraphBreakRegex();

    [GeneratedRegex(
        @"</?p[^>]*>",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex ParagraphTagRegex();

    [GeneratedRegex(
        @"<(?<closing>/)?(?<name>[a-zA-Z][a-zA-Z0-9:-]*)(?<attrs>[^<>]*)>",
        RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex TagRegex();

    [GeneratedRegex(
        @"(?:^|\s)href\s*=\s*(?:""(?<dq>[^""]*)""|'(?<sq>[^']*)'|(?<uq>[^\s>]+))",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex HrefAttrRegex();

    [GeneratedRegex(
        @"<a\s+href=""(?<href>[^""]*)"">(?<label>.*?)</a>",
        RegexOptions.Singleline | RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex SanitizedLinkRegex();

    public static string Sanitize(string input)
    {
        var normalized = BrTagRegex().Replace(input, "\n");
        normalized = ParagraphBreakRegex().Replace(normalized, "\n\n");
        normalized = ParagraphTagRegex().Replace(normalized, string.Empty);

        var output = new StringBuilder(normalized.Length);
        var openTags = new Stack<string>();
        var position = 0;
        var dropDepth = 0;
        string? dropTagName = null;

        foreach (Match match in TagRegex().Matches(normalized))
        {
            if (dropDepth == 0 && match.Index > position)
            {
                AppendSafeText(output, normalized.AsSpan(position, match.Index - position));
            }

            position = match.Index + match.Length;
            var isClosing = match.Groups["closing"].Success;
            var tagName = match.Groups["name"].Value.ToLowerInvariant();

            if (dropDepth > 0)
            {
                if (string.Equals(tagName, dropTagName, StringComparison.Ordinal))
                {
                    dropDepth += isClosing ? -1 : 1;
                    if (dropDepth == 0)
                    {
                        dropTagName = null;
                    }
                }

                continue;
            }

            if (DropContentTags.Contains(tagName))
            {
                if (!isClosing && !match.Groups["attrs"].Value.TrimEnd().EndsWith('/'))
                {
                    dropDepth = 1;
                    dropTagName = tagName;
                }

                continue;
            }

            if (!AllowedTags.Contains(tagName))
            {
                continue;
            }

            if (isClosing)
            {
                CloseMatchingTag(output, openTags, tagName);
                continue;
            }

            if (tagName == "a")
            {
                var safeHref = ExtractSafeHref(match.Groups["attrs"].Value);
                if (safeHref is not null)
                {
                    output
                        .Append("<a href=\"")
                        .Append(WebUtility.HtmlEncode(safeHref))
                        .Append("\">");
                }
                else
                {
                    output.Append("<a>");
                }

                openTags.Push(tagName);
                continue;
            }

            output.Append('<').Append(tagName).Append('>');
            openTags.Push(tagName);
        }

        if (dropDepth == 0 && position < normalized.Length)
        {
            AppendSafeText(output, normalized.AsSpan(position));
        }

        while (openTags.TryPop(out var unclosed))
        {
            output.Append("</").Append(unclosed).Append('>');
        }

        return output.ToString().Trim();
    }

    private static void CloseMatchingTag(
        StringBuilder output,
        Stack<string> openTags,
        string tagName
    )
    {
        if (!openTags.Contains(tagName))
        {
            return;
        }

        while (openTags.TryPop(out var open))
        {
            output.Append("</").Append(open).Append('>');
            if (string.Equals(open, tagName, StringComparison.Ordinal))
            {
                break;
            }
        }
    }

    public static string ToPlainText(string html)
    {
        var normalized = BrTagRegex().Replace(html, "\n");
        var output = new StringBuilder(normalized.Length);
        var openTags = new Stack<string>();
        var position = 0;
        var dropDepth = 0;
        string? dropTagName = null;

        foreach (Match match in TagRegex().Matches(normalized))
        {
            if (dropDepth == 0 && match.Index > position)
            {
                output.Append(normalized.AsSpan(position, match.Index - position));
            }

            position = match.Index + match.Length;
            var isClosing = match.Groups["closing"].Success;
            var tagName = match.Groups["name"].Value.ToLowerInvariant();

            if (dropDepth > 0)
            {
                if (string.Equals(tagName, dropTagName, StringComparison.Ordinal))
                {
                    dropDepth += isClosing ? -1 : 1;
                    if (dropDepth == 0)
                    {
                        dropTagName = null;
                    }
                }

                continue;
            }

            if (
                DropContentTags.Contains(tagName)
                && !isClosing
                && !match.Groups["attrs"].Value.TrimEnd().EndsWith('/')
            )
            {
                dropDepth = 1;
                dropTagName = tagName;
            }
        }

        if (dropDepth == 0 && position < normalized.Length)
        {
            output.Append(normalized.AsSpan(position));
        }

        return WebUtility.HtmlDecode(output.ToString());
    }

    public static string ToVkText(string sanitizedHtml)
    {
        var expanded = SanitizedLinkRegex()
            .Replace(sanitizedHtml, static match =>
            {
                var href = match.Groups["href"].Value;
                var label = match.Groups["label"].Value;
                return string.Equals(label, href, StringComparison.Ordinal)
                    ? href
                    : $"{label} ({href})";
            });
        return ToPlainText(expanded);
    }

    private static void AppendSafeText(StringBuilder output, ReadOnlySpan<char> text)
    {
        foreach (var ch in text)
        {
            switch (ch)
            {
                case '<':
                    output.Append("&lt;");
                    break;
                case '>':
                    output.Append("&gt;");
                    break;
                default:
                    output.Append(ch);
                    break;
            }
        }
    }

    private static string? ExtractSafeHref(string attributes)
    {
        var match = HrefAttrRegex().Match(attributes);
        if (!match.Success)
        {
            return null;
        }

        var raw =
            match.Groups["dq"].Success ? match.Groups["dq"].Value
            : match.Groups["sq"].Success ? match.Groups["sq"].Value
            : match.Groups["uq"].Value;

        var decoded = WebUtility.HtmlDecode(raw).Trim();
        var schemeCheck = new string(
            decoded.Where(c => !char.IsControl(c) && !char.IsWhiteSpace(c)).ToArray()
        );
        var colonIndex = schemeCheck.IndexOf(':');
        if (colonIndex <= 0)
        {
            return null;
        }

        var scheme = schemeCheck[..colonIndex];
        return AllowedSchemes.Contains(scheme) ? decoded : null;
    }
}
