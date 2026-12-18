using System.Globalization;
using System.Text.Json;
using FanFan.Api.Configuration;
using FanFan.Api.Integrations.Messaging;
using Microsoft.Extensions.Options;

namespace FanFan.Api.Integrations.Vk;

public sealed class VkApiException(int errorCode, string errorMessage)
    : Exception($"VK API error {errorCode}: {errorMessage}")
{
    public int ErrorCode { get; } = errorCode;

    public string ErrorMessage { get; } = errorMessage;
}

public interface IVkCommunityClient
{
    Task<bool> IsMessagesFromGroupAllowedAsync(long userId, CancellationToken ct);

    Task<long> SendMessageAsync(
        long peerId,
        string message,
        int randomId,
        object keyboard,
        CancellationToken ct
    );

    Task DeleteMessageAsync(long messageId, CancellationToken ct);
}

public sealed class VkSendLimiter() : SendRateLimiter(requestsPerSecond: 18);

public sealed partial class VkCommunityClient(
    HttpClient httpClient,
    IOptions<FanFanOptions> options,
    VkSendLimiter limiter,
    ILogger<VkCommunityClient> logger
) : IVkCommunityClient
{
    private const string VkApiVersion = "5.199";
    private const string MethodBaseUrl = "https://api.vk.ru/method/";
    private const int FloodRetryAfterSeconds = 1;
    private static readonly JsonSerializerOptions KeyboardJsonOptions = new()
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static readonly HashSet<int> UserRevokedCodes = [900, 901, 902];
    private static readonly HashSet<int> UserUnreachableCodes = [7, 15, 987, 988, 1021];
    private static readonly HashSet<int> FloodCodes = [6, 9];
    private static readonly HashSet<int> AuthCodes = [5, 27, 28];

    [LoggerMessage(
        1,
        LogLevel.Error,
        "VK group token is invalid or unauthorized (error {ErrorCode})"
    )]
    private static partial void LogAuthError(ILogger logger, int errorCode);

    [LoggerMessage(2, LogLevel.Error, "VK rejected notification keyboard (error {ErrorCode})")]
    private static partial void LogKeyboardError(ILogger logger, int errorCode);

    public async Task<bool> IsMessagesFromGroupAllowedAsync(long userId, CancellationToken ct)
    {
        var vk = RequireConfigured();
        var result = await CallMethodAsync(
            vk.GroupToken,
            "messages.isMessagesFromGroupAllowed",
            [
                new("group_id", vk.GroupId!.Value.ToString(CultureInfo.InvariantCulture)),
                new("user_id", userId.ToString(CultureInfo.InvariantCulture)),
            ],
            ct
        );
        return result.TryGetProperty("is_allowed", out var allowed)
            && (
                allowed.ValueKind == JsonValueKind.True
                || (allowed.ValueKind == JsonValueKind.Number && allowed.GetInt32() != 0)
            );
    }

    public async Task<long> SendMessageAsync(
        long peerId,
        string message,
        int randomId,
        object keyboard,
        CancellationToken ct
    )
    {
        var vk = RequireConfigured();
        var keyboardJson = JsonSerializer.Serialize(keyboard, KeyboardJsonOptions);
        var result = await CallMethodAsync(
            vk.GroupToken,
            "messages.send",
            [
                new("peer_id", peerId.ToString(CultureInfo.InvariantCulture)),
                new("message", message),
                new("random_id", randomId.ToString(CultureInfo.InvariantCulture)),
                new("keyboard", keyboardJson),
                new("dont_parse_links", "1"),
            ],
            ct
        );
        return result.GetInt64();
    }

    public async Task DeleteMessageAsync(long messageId, CancellationToken ct)
    {
        var vk = RequireConfigured();
        _ = await CallMethodAsync(
            vk.GroupToken,
            "messages.delete",
            [
                new("message_ids", messageId.ToString(CultureInfo.InvariantCulture)),
                new("delete_for_all", "0"),
            ],
            ct
        );
    }

    private VkOptions RequireConfigured()
    {
        var vk = options.Value.Vk;
        if (!vk.NotificationsReady)
        {
            throw new NotificationChannelUnavailableException(
                "VK community credentials are not configured."
            );
        }

        return vk;
    }

    private async Task<JsonElement> CallMethodAsync(
        string token,
        string method,
        IReadOnlyList<KeyValuePair<string, string>> parameters,
        CancellationToken ct
    )
    {
        await limiter.WaitAsync(ct);

        var form = new List<KeyValuePair<string, string>>(parameters.Count + 2)
        {
            new("access_token", token),
            new("v", VkApiVersion),
        };
        form.AddRange(parameters);

        using var content = new FormUrlEncodedContent(form);
        using var response = await httpClient.PostAsync($"{MethodBaseUrl}{method}", content, ct);
        response.EnsureSuccessStatusCode();

        using var document = await JsonDocument.ParseAsync(
            await response.Content.ReadAsStreamAsync(ct),
            cancellationToken: ct
        );
        var root = document.RootElement;
        if (root.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object)
        {
            var code =
                error.TryGetProperty("error_code", out var c) && c.TryGetInt32(out var parsedCode)
                    ? parsedCode
                    : 0;
            var message =
                error.TryGetProperty("error_msg", out var m) && m.ValueKind == JsonValueKind.String
                    ? m.GetString() ?? string.Empty
                    : string.Empty;
            ThrowForVkError(code, message);
        }

        return root.TryGetProperty("response", out var payload) ? payload.Clone() : default;
    }

    private void ThrowForVkError(int code, string message)
    {
        if (FloodCodes.Contains(code))
        {
            throw new NotificationRetryAfterException(FloodRetryAfterSeconds, message);
        }

        if (UserRevokedCodes.Contains(code))
        {
            throw new UserRevokedChannelException(message);
        }

        if (UserUnreachableCodes.Contains(code))
        {
            throw new UserNotReachableException(message);
        }

        if (AuthCodes.Contains(code))
        {
            LogAuthError(logger, code);
            throw new NotificationChannelUnavailableException(message);
        }

        if (code is 911 or 912)
        {
            LogKeyboardError(logger, code);
            throw new NotificationChannelUnavailableException(message);
        }

        throw new VkApiException(code, message);
    }
}
