using System.Text.RegularExpressions;
using Sentry;
using Sentry.AspNetCore;
using Sentry.Extensibility;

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

    public static void ConfigureSentry(SentryAspNetCoreOptions options)
    {
        options.Dsn ??= Environment.GetEnvironmentVariable("SENTRY_DSN") ?? string.Empty;
        options.AddExceptionFilter(new ExpectedDomainExceptionFilter());
        options.SetBeforeSend(RedactEvent);
        options.SetBeforeBreadcrumb(RedactBreadcrumb);
        options.SetBeforeSendTransaction(RedactTransaction);
    }

    public static SentryEvent RedactEvent(SentryEvent sentryEvent)
    {
        if (sentryEvent.Request.Url is { } url)
        {
            sentryEvent.Request.Url = Redact(url);
        }

        if (sentryEvent.TransactionName is { } txName)
        {
            sentryEvent.TransactionName = Redact(txName);
        }

        if (sentryEvent.Message?.Formatted is { } formatted)
        {
            var redacted = Redact(formatted);
            if (!ReferenceEquals(redacted, formatted))
            {
                sentryEvent.Message = new SentryMessage
                {
                    Formatted = redacted,
                    Message = sentryEvent.Message.Message is { } template ? Redact(template) : null,
                };
            }
        }

        return sentryEvent;
    }

    public static Breadcrumb RedactBreadcrumb(Breadcrumb breadcrumb)
    {
        var message = breadcrumb.Message is { } msg ? Redact(msg) : null;
        var changed = !ReferenceEquals(message, breadcrumb.Message);

        Dictionary<string, string>? redactedData = null;
        if (breadcrumb.Data is { Count: > 0 } data)
        {
            foreach (var (key, val) in data)
            {
                var next = val is not null ? Redact(val) : string.Empty;
                if (redactedData is not null)
                {
                    redactedData[key] = next;
                }
                else if (val is not null && !ReferenceEquals(next, val))
                {
                    changed = true;
                    redactedData = new Dictionary<string, string>(data, StringComparer.Ordinal)
                    {
                        [key] = next,
                    };
                }
            }
        }

        return changed
            ? new Breadcrumb(
                message ?? string.Empty,
                breadcrumb.Type ?? string.Empty,
                redactedData ?? breadcrumb.Data,
                breadcrumb.Category,
                breadcrumb.Level
            )
            : breadcrumb;
    }

    public static SentryTransaction RedactTransaction(SentryTransaction transaction)
    {
        if (transaction.Request.Url is { } url)
        {
            transaction.Request.Url = Redact(url);
        }

        foreach (var span in transaction.Spans)
        {
            if (span.Description is { } description)
            {
                span.Description = Redact(description);
            }
        }

        return transaction;
    }

    public static void UseRedactedLoggerScopes(this ILoggingBuilder logging)
    {
        var services = logging.Services;
        for (var i = 0; i < services.Count; i++)
        {
            var descriptor = services[i];
            if (descriptor.ServiceType != typeof(ILoggerProvider))
            {
                continue;
            }

            if (descriptor.ImplementationType is { } implType)
            {
                services[i] = ServiceDescriptor.Singleton<ILoggerProvider>(
                    sp => new RedactingLoggerProvider(
                        (ILoggerProvider)ActivatorUtilities.CreateInstance(sp, implType)
                    )
                );
            }
            else if (descriptor.ImplementationFactory is { } factory)
            {
                services[i] = ServiceDescriptor.Singleton<ILoggerProvider>(
                    sp => new RedactingLoggerProvider((ILoggerProvider)factory(sp))
                );
            }
        }
    }

    internal sealed class ExpectedDomainExceptionFilter : IExceptionFilter
    {
        public bool Filter(Exception ex) =>
            ex
                is InputValidationException
                    or OperationCanceledException
                    or AppException { StatusCode: < StatusCodes.Status500InternalServerError }
                    or BadHttpRequestException
                    {
                        StatusCode: < StatusCodes.Status500InternalServerError
                    };
    }
}

public sealed class RedactingLoggerProvider(ILoggerProvider inner)
    : ILoggerProvider,
        ISupportExternalScope
{
    public ILogger CreateLogger(string categoryName) => inner.CreateLogger(categoryName);

    public void SetScopeProvider(IExternalScopeProvider scopeProvider)
    {
        if (inner is ISupportExternalScope scoped)
        {
            scoped.SetScopeProvider(new RedactingScopeProvider(scopeProvider));
        }
    }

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
