using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging.Console;

namespace FanFan.Api.Common;

public static partial class WebhookLogRedaction
{
    private const string RedactedSegment = "/webhooks/tcloud/[redacted]";

    [GeneratedRegex(
        @"/webhooks/tcloud/[^/?#\s]+",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex TcloudWebhookPathRegex();

    public static string Redact(string value) =>
        value.Contains("/webhooks/tcloud/", StringComparison.OrdinalIgnoreCase)
            ? TcloudWebhookPathRegex().Replace(value, RedactedSegment)
            : value;

    public static void UseRedactedConsoleLogger(this ILoggingBuilder logging)
    {
        var services = logging.Services;
        for (var i = 0; i < services.Count; i++)
        {
            var descriptor = services[i];
            if (
                descriptor.ServiceType == typeof(ILoggerProvider)
                && descriptor.ImplementationType == typeof(ConsoleLoggerProvider)
            )
            {
                services[i] = ServiceDescriptor.Singleton<ILoggerProvider>(
                    sp => new RedactingLoggerProvider(
                        ActivatorUtilities.CreateInstance<ConsoleLoggerProvider>(sp)
                    )
                );
            }
        }
    }
}

public sealed class RedactingLoggerProvider(ConsoleLoggerProvider inner)
    : ILoggerProvider,
        ISupportExternalScope
{
    public ILogger CreateLogger(string categoryName) => inner.CreateLogger(categoryName);

    public void SetScopeProvider(IExternalScopeProvider scopeProvider) =>
        inner.SetScopeProvider(new RedactingScopeProvider(scopeProvider));

    public void Dispose() => inner.Dispose();
}

public sealed class RedactingScopeProvider(IExternalScopeProvider inner) : IExternalScopeProvider
{
    public void ForEachScope<TState>(Action<object?, TState> callback, TState state)
    {
        inner.ForEachScope(
            (scope, innerState) =>
            {
                innerState.Callback(RedactScope(scope), innerState.State);
            },
            (Callback: callback, State: state)
        );
    }

    public IDisposable Push(object? state) => inner.Push(state);

    private static object? RedactScope(object? scope)
    {
        if (scope is string text)
        {
            return WebhookLogRedaction.Redact(text);
        }

        if (scope is not IEnumerable<KeyValuePair<string, object?>> entries)
        {
            return scope;
        }

        List<KeyValuePair<string, object?>>? copy = null;
        var index = 0;
        foreach (var entry in entries)
        {
            var redacted = entry.Value is string s ? WebhookLogRedaction.Redact(s) : entry.Value;
            if (copy is not null)
            {
                copy.Add(new KeyValuePair<string, object?>(entry.Key, redacted));
            }
            else if (!ReferenceEquals(redacted, entry.Value))
            {
                copy = entries.Take(index).ToList();
                copy.Add(new KeyValuePair<string, object?>(entry.Key, redacted));
            }

            index++;
        }

        return copy is null ? scope : new RedactedKeyValueScope(copy);
    }

    private sealed class RedactedKeyValueScope(IReadOnlyList<KeyValuePair<string, object?>> entries)
        : IReadOnlyList<KeyValuePair<string, object?>>
    {
        public KeyValuePair<string, object?> this[int index] => entries[index];

        public int Count => entries.Count;

        public IEnumerator<KeyValuePair<string, object?>> GetEnumerator() =>
            entries.GetEnumerator();

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() =>
            GetEnumerator();

        public override string ToString() =>
            string.Join(", ", entries.Select(e => $"{e.Key}:{e.Value}"));
    }
}
