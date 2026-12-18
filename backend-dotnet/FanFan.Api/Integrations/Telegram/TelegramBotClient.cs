using System.Net;
using System.Text.Json;
using FanFan.Api.Configuration;
using FanFan.Api.Integrations.Messaging;
using Microsoft.Extensions.Options;

namespace FanFan.Api.Integrations.Telegram;

public sealed class TelegramApiException(HttpStatusCode statusCode, string description)
    : Exception($"Telegram API error {(int)statusCode}: {description}")
{
    public HttpStatusCode StatusCode { get; } = statusCode;

    public string Description { get; } = description;
}

public interface ITelegramBotClient
{
    Task SendMessageAsync(long chatId, string text, object replyMarkup, CancellationToken ct);
}

public sealed class TelegramSendLimiter() : SendRateLimiter(requestsPerSecond: 25);

public sealed partial class TelegramBotClient(
    HttpClient httpClient,
    IOptions<FanFanOptions> options,
    TelegramSendLimiter limiter,
    ILogger<TelegramBotClient> logger
) : ITelegramBotClient
{
    private const string ApiBaseUrl = "https://api.telegram.org";

    [LoggerMessage(1, LogLevel.Warning, "Telegram rejected message as bad request: {Reason}")]
    private static partial void LogBadRequest(ILogger logger, string reason);

    [LoggerMessage(2, LogLevel.Error, "Telegram bot token is invalid or unauthorized")]
    private static partial void LogUnauthorized(ILogger logger);

    public async Task SendMessageAsync(
        long chatId,
        string text,
        object replyMarkup,
        CancellationToken ct
    )
    {
        var bot = options.Value.Bot;
        if (!bot.NotificationsReady)
        {
            throw new NotificationChannelUnavailableException(
                "Telegram bot token is not configured."
            );
        }

        await limiter.WaitAsync(ct);

        using var response = await httpClient.PostAsJsonAsync(
            $"{ApiBaseUrl}/bot{bot.Token}/sendMessage",
            new
            {
                chat_id = chatId,
                text,
                parse_mode = "HTML",
                link_preview_options = new { is_disabled = true },
                reply_markup = replyMarkup,
            },
            ct
        );

        if (response.IsSuccessStatusCode)
        {
            return;
        }

        await ThrowForErrorAsync(response, ct);
    }

    private async Task ThrowForErrorAsync(HttpResponseMessage response, CancellationToken ct)
    {
        string description = response.ReasonPhrase ?? string.Empty;
        int? retryAfter = null;
        try
        {
            using var doc = await JsonDocument.ParseAsync(
                await response.Content.ReadAsStreamAsync(ct),
                cancellationToken: ct
            );
            var root = doc.RootElement;
            if (
                root.TryGetProperty("description", out var desc)
                && desc.ValueKind == JsonValueKind.String
            )
            {
                description = desc.GetString() ?? description;
            }

            if (
                response.StatusCode == HttpStatusCode.TooManyRequests
                && root.TryGetProperty("parameters", out var parameters)
                && parameters.TryGetProperty("retry_after", out var retry)
                && retry.TryGetInt32(out var seconds)
            )
            {
                retryAfter = seconds;
            }
        }
        catch (JsonException)
        {
            // Keep the HTTP status and reason phrase when Telegram returns non-JSON.
        }

        switch (response.StatusCode)
        {
            case HttpStatusCode.TooManyRequests when retryAfter is not null:
                throw new NotificationRetryAfterException(retryAfter.Value, description);
            case HttpStatusCode.Forbidden:
                throw new UserRevokedChannelException(description);
            case HttpStatusCode.BadRequest:
                LogBadRequest(logger, description);
                throw new UserNotReachableException(description);
            case HttpStatusCode.Unauthorized:
                LogUnauthorized(logger);
                throw new NotificationChannelUnavailableException(description);
            default:
                throw new TelegramApiException(response.StatusCode, description);
        }
    }
}
