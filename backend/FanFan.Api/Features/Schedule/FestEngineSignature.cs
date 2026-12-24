using System.Text;
using StandardWebhooks;
using StandardWebhooks.Exceptions;

namespace FanFan.Api.Features.Schedule;

public static class FestEngineSignature
{
    // The SDK re-encodes text for verification. Never substitute malformed bytes.
    private static readonly UTF8Encoding StrictUtf8 = new(
        encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: true
    );

    public static bool Verify(
        string? secret,
        string? webhookId,
        string? webhookTimestamp,
        string? webhookSignature,
        ReadOnlySpan<byte> body
    )
    {
        if (string.IsNullOrEmpty(secret))
        {
            return false;
        }

        try
        {
            var webhook = new Webhook(secret);
            webhook.Verify(StrictUtf8.GetString(body).AsSpan(), name =>
                name switch
                {
                    "webhook-id" => webhookId,
                    "webhook-timestamp" => webhookTimestamp,
                    "webhook-signature" => webhookSignature,
                    _ => null,
                }
            );
            return true;
        }
        catch (Exception ex)
            when (ex
                    is WebhookVerificationException
                        or EmptyWebhookSecretException
                        or FormatException
                        or DecoderFallbackException
            )
        {
            return false;
        }
    }
}
