using System.Buffers.Text;
using System.Security.Cryptography;

namespace FanFan.Api.Configuration;

/// <summary>
/// Derives and verifies the RFC 8292 uncompressed P-256 VAPID applicationServerKey from PEM files.
/// </summary>
public static partial class VapidKeyReader
{
    [LoggerMessage(2, LogLevel.Warning, "VAPID keys unavailable. Push enrollment disabled.")]
    private static partial void Unavailable(ILogger logger);

    private const string NistP256Oid = "1.2.840.10045.3.1.7";
    private const int CoordinateSize = 32;

    public static string? TryLoadPublicKey(
        PushOptions pushOptions,
        string baseDirectory,
        ILogger? logger = null
    )
    {
        try
        {
            return EncodeUncompressedPublicPoint(LoadPrivateKey(pushOptions, baseDirectory));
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
            if (logger is not null)
            {
                Unavailable(logger);
            }
            return null;
        }
    }

    public static string DeriveApplicationServerKeyFromPrivatePem(string privatePem) =>
        EncodeUncompressedPublicPoint(ImportPrivateKey(privatePem));

    internal static ECParameters LoadPrivateKey(PushOptions options, string baseDirectory)
    {
        var path = options.PrivateKeyPath;
        if (!Path.IsPathRooted(path))
        {
            path = Path.GetFullPath(Path.Combine(baseDirectory, path));
        }
        return ImportPrivateKey(File.ReadAllText(path));
    }

    private static ECParameters ImportPrivateKey(string privatePem)
    {
        using var ecdsa = ECDsa.Create();
        ecdsa.ImportFromPem(privatePem);
        // Require private parameters so a public-only PEM fails validation before push delivery runs.
        var parameters = ecdsa.ExportParameters(includePrivateParameters: true);
        if (parameters.D is not { Length: > 0 })
        {
            throw new CryptographicException("Expected a P-256 VAPID private key.");
        }

        EnsureP256(parameters);
        return parameters;
    }

    private static void EnsureP256(ECParameters parameters)
    {
        var oid = parameters.Curve.Oid?.Value;
        var friendly = parameters.Curve.Oid?.FriendlyName;
        var isP256 =
            string.Equals(oid, NistP256Oid, StringComparison.Ordinal)
            || string.Equals(friendly, "nistP256", StringComparison.OrdinalIgnoreCase)
            || string.Equals(friendly, "ECDSA_P256", StringComparison.OrdinalIgnoreCase);
        if (!isP256)
        {
            throw new ArgumentException("Expected a P-256 VAPID key.", nameof(parameters));
        }
    }

    internal static string EncodeUncompressedPublicPoint(ECParameters parameters)
    {
        if (
            parameters.Q.X is not { Length: CoordinateSize } x
            || parameters.Q.Y is not { Length: CoordinateSize } y
        )
        {
            throw new CryptographicException("Invalid P-256 public key coordinates.");
        }

        Span<byte> point = stackalloc byte[1 + (CoordinateSize * 2)];
        point[0] = 0x04;
        x.CopyTo(point[1..(1 + CoordinateSize)]);
        y.CopyTo(point[(1 + CoordinateSize)..]);
        return Base64Url.EncodeToString(point);
    }
}
