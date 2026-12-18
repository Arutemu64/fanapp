using System.Buffers.Text;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text.Json;
using FanFan.Api.Configuration;
using FanFan.Api.Integrations.Messaging;
using Lib.Net.Http.WebPush;
using Lib.Net.Http.WebPush.Authentication;
using Microsoft.Extensions.Options;

namespace FanFan.Api.Integrations.Push;

public sealed record WebPushSubscriptionData(string Endpoint, string P256dh, string Auth);

public sealed record WebPushResult(int StatusCode, int? RetryAfterSeconds);

public interface IWebPushClient
{
    void EnsureAvailable();

    Task<WebPushResult> SendAsync(
        WebPushSubscriptionData subscription,
        object messageData,
        int ttlSeconds,
        string urgency,
        string? topic,
        CancellationToken ct
    );
}

/// <summary>
/// Web Push sender backed by Lib.Net.Http.WebPush (RFC 8291 aes128gcm and RFC 8292 VAPID ES256).
/// </summary>
public sealed partial class WebPushClient(
    HttpClient httpClient,
    IOptions<FanFanOptions> options,
    IHostEnvironment environment,
    ILogger<WebPushClient> logger
) : IWebPushClient
{
    private const int DefaultRetryAfterSeconds = 5;
    private readonly Lock _keyLock = new();
    private VapidAuthentication? _vapid;

    [LoggerMessage(
        1,
        LogLevel.Error,
        "VAPID keys are missing or invalid — cannot send push notifications"
    )]
    private static partial void LogVapidUnavailable(ILogger logger, Exception exception);

    public void EnsureAvailable() => _ = GetVapid();

    public async Task<WebPushResult> SendAsync(
        WebPushSubscriptionData subscription,
        object messageData,
        int ttlSeconds,
        string urgency,
        string? topic,
        CancellationToken ct
    )
    {
        var vapid = GetVapid();
        if (!IsSafeEndpointSyntax(subscription.Endpoint, out var endpointUri))
        {
            throw new UserNotReachableException("Invalid push subscription endpoint URL.");
        }

        var pushSubscription = new PushSubscription { Endpoint = endpointUri.AbsoluteUri };
        pushSubscription.SetKey(PushEncryptionKeyName.P256DH, subscription.P256dh);
        pushSubscription.SetKey(PushEncryptionKeyName.Auth, subscription.Auth);

        var pushMessage = new PushMessage(JsonSerializer.Serialize(messageData))
        {
            TimeToLive = Math.Max(0, ttlSeconds),
            Urgency = ParseUrgency(urgency),
            Topic = string.IsNullOrEmpty(topic) ? null : topic,
        };

        // PushServiceClient does not own the injected HttpClient from IHttpClientFactory.
        var client = new PushServiceClient(httpClient) { DefaultAuthentication = vapid };

        try
        {
            await client.RequestPushMessageDeliveryAsync(pushSubscription, pushMessage, ct);
            return new WebPushResult(StatusCodes.Status201Created, null);
        }
        catch (PushServiceClientException ex)
        {
            return new WebPushResult((int)ex.StatusCode, ParseRetryAfter(ex));
        }
        catch (HttpRequestException ex)
            when (ex.InnerException is UserNotReachableException unreachable)
        {
            ExceptionDispatchInfo.Throw(unreachable);
            throw; // Unreachable; keeps the compiler's return-path check happy.
        }
    }

    /// <summary>
    /// Resolves the destination once and connects directly to a verified public IP to prevent DNS rebinding.
    /// </summary>
    public static async ValueTask<Stream> ConnectToPublicAddressAsync(
        SocketsHttpConnectionContext context,
        CancellationToken ct
    )
    {
        var host = context.DnsEndPoint.Host;
        if (
            string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)
        )
        {
            throw new UserNotReachableException("Push subscription endpoint targets localhost.");
        }

        var addresses = await ResolveCheckedPublicAddressesAsync(host, ct);
        Exception? lastError = null;
        foreach (var address in addresses)
        {
            var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp)
            {
                NoDelay = true,
            };
            try
            {
                await socket.ConnectAsync(address, context.DnsEndPoint.Port, ct);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch (Exception ex) when (ex is SocketException && !ct.IsCancellationRequested)
            {
                socket.Dispose();
                lastError = ex;
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }

        throw new HttpRequestException("Failed to connect to push service.", lastError);
    }

    internal static async Task<IPAddress[]> ResolveCheckedPublicAddressesAsync(
        string host,
        CancellationToken ct
    )
    {
        if (IPAddress.TryParse(host, out var literalIp))
        {
            if (IsNonPublicIp(literalIp))
            {
                throw new UserNotReachableException(
                    "Push subscription endpoint targets a non-public address."
                );
            }

            return [literalIp];
        }

        IPAddress[] addresses;
        try
        {
            addresses = await Dns.GetHostAddressesAsync(host, ct);
        }
        catch (Exception ex) when (ex is SocketException or ArgumentException)
        {
            throw new UserNotReachableException(
                "Push subscription endpoint DNS lookup failed.",
                ex
            );
        }

        if (addresses.Length == 0 || addresses.Any(IsNonPublicIp))
        {
            throw new UserNotReachableException(
                "Push subscription endpoint resolves to a non-public address."
            );
        }

        return addresses;
    }

    public static bool IsSafeEndpointSyntax(string endpoint, out Uri uri)
    {
        if (
            !Uri.TryCreate(endpoint, UriKind.Absolute, out var parsed)
            || parsed.Scheme != Uri.UriSchemeHttps
            || string.IsNullOrWhiteSpace(parsed.Host)
        )
        {
            uri = null!;
            return false;
        }

        if (
            string.Equals(parsed.Host, "localhost", StringComparison.OrdinalIgnoreCase)
            || parsed.Host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)
        )
        {
            uri = null!;
            return false;
        }

        if (IPAddress.TryParse(parsed.Host, out var ip) && IsNonPublicIp(ip))
        {
            uri = null!;
            return false;
        }

        uri = parsed;
        return true;
    }

    private static bool IsNonPublicIp(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (IPAddress.IsLoopback(address))
        {
            return true;
        }

        var bytes = address.GetAddressBytes();
        if (address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
        {
            return bytes[0] == 0
                || bytes[0] == 10
                || bytes[0] == 127
                || (bytes[0] == 100 && bytes[1] is >= 64 and <= 127)
                || (bytes[0] == 169 && bytes[1] == 254)
                || (bytes[0] == 172 && bytes[1] is >= 16 and <= 31)
                || (bytes[0] == 192 && bytes[1] == 168)
                || bytes[0] >= 224;
        }

        if (address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6)
        {
            return address.Equals(IPAddress.IPv6None)
                || address.Equals(IPAddress.IPv6Any)
                || address.IsIPv6LinkLocal
                || address.IsIPv6SiteLocal
                || address.IsIPv6Multicast
                || (bytes[0] & 0xFE) == 0xFC;
        }

        return true;
    }

    private VapidAuthentication GetVapid()
    {
        lock (_keyLock)
        {
            if (_vapid is not null)
            {
                return _vapid;
            }

            try
            {
                var push = options.Value.Push;
                var baseDir = environment.ContentRootPath;
                var privatePath = ResolvePath(push.PrivateKeyPath, baseDir);
                var publicPath = ResolvePath(push.PublicKeyPath, baseDir);
                var privatePem = File.ReadAllText(privatePath);
                var publicPem = File.ReadAllText(publicPath);
                var derivedPublicKey = VapidKeyReader.DeriveApplicationServerKeyFromPrivatePem(
                    privatePem
                );
                VapidKeyReader.VerifyPublicPem(publicPem, derivedPublicKey);

                _vapid = BuildVapidAuthentication(privatePem, derivedPublicKey, push.Subscriber);
                return _vapid;
            }
            catch (Exception ex)
                when (ex
                        is IOException
                            or UnauthorizedAccessException
                            or CryptographicException
                            or ArgumentException
                            or InvalidOperationException
                )
            {
                LogVapidUnavailable(logger, ex);
                throw new NotificationChannelUnavailableException(
                    "VAPID keys are unavailable.",
                    ex
                );
            }
        }
    }

    public static VapidAuthentication BuildVapidAuthentication(
        string privateKeyPem,
        string publicKeyBase64Url,
        string subscriber
    )
    {
        using var ecdsa = ECDsa.Create();
        ecdsa.ImportFromPem(privateKeyPem);
        var parameters = ecdsa.ExportParameters(includePrivateParameters: true);
        if (parameters.D is not { Length: > 0 } privateScalar)
        {
            throw new CryptographicException("Invalid P-256 VAPID private key.");
        }

        var subject =
            subscriber.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)
            || subscriber.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                ? subscriber
                : $"mailto:{subscriber}";

        return new VapidAuthentication(publicKeyBase64Url, Base64Url.EncodeToString(privateScalar))
        {
            Subject = subject,
        };
    }

    private static PushMessageUrgency ParseUrgency(string urgency) =>
        urgency switch
        {
            "very-low" => PushMessageUrgency.VeryLow,
            "low" => PushMessageUrgency.Low,
            "high" => PushMessageUrgency.High,
            _ => PushMessageUrgency.Normal,
        };

    private static int? ParseRetryAfter(PushServiceClientException ex)
    {
        var status = (int)ex.StatusCode;
        if (
            status != StatusCodes.Status429TooManyRequests
            && status < StatusCodes.Status500InternalServerError
        )
        {
            return null;
        }

        if (ex.Headers?.RetryAfter?.Delta is { } delta && delta.TotalSeconds >= 1)
        {
            return (int)Math.Ceiling(delta.TotalSeconds);
        }

        if (ex.Headers?.TryGetValues("Retry-After", out var values) == true)
        {
            var raw = values.FirstOrDefault();
            if (
                int.TryParse(
                    raw,
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out var seconds
                )
                && seconds > 0
            )
            {
                return seconds;
            }
        }

        return DefaultRetryAfterSeconds;
    }

    private static string ResolvePath(string path, string baseDirectory) =>
        Path.IsPathRooted(path) ? path : Path.GetFullPath(Path.Combine(baseDirectory, path));
}
