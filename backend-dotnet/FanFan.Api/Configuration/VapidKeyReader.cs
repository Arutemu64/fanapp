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
        var privatePath = ResolvePath(pushOptions.PrivateKeyPath, baseDirectory);
        var publicPath = ResolvePath(pushOptions.PublicKeyPath, baseDirectory);

        try
        {
            var derived = DeriveApplicationServerKeyFromPrivatePem(File.ReadAllText(privatePath));
            VerifyPublicPem(File.ReadAllText(publicPath), derived);
            return derived;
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

    public static string DeriveApplicationServerKeyFromPrivatePem(string privatePem)
    {
        using var ecdsa = ECDsa.Create();
        ecdsa.ImportFromPem(privatePem);
        EnsureP256(ecdsa);
        return EncodeUncompressedPublicPoint(
            ecdsa.ExportParameters(includePrivateParameters: false)
        );
    }

    public static void VerifyPublicPem(string publicPem, string expectedKey)
    {
        using var ecdsa = ECDsa.Create();
        ecdsa.ImportFromPem(publicPem);
        EnsureP256(ecdsa);
        var actual = EncodeUncompressedPublicPoint(
            ecdsa.ExportParameters(includePrivateParameters: false)
        );
        if (!string.Equals(actual, expectedKey, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("VAPID public and private keys disagree.");
        }
    }

    private static void EnsureP256(ECDsa ecdsa)
    {
        var parameters = ecdsa.ExportParameters(includePrivateParameters: false);
        var oid = parameters.Curve.Oid?.Value;
        var friendly = parameters.Curve.Oid?.FriendlyName;
        var isP256 =
            string.Equals(oid, NistP256Oid, StringComparison.Ordinal)
            || string.Equals(friendly, "nistP256", StringComparison.OrdinalIgnoreCase)
            || string.Equals(friendly, "ECDSA_P256", StringComparison.OrdinalIgnoreCase);
        if (!isP256)
        {
            throw new ArgumentException("Expected a P-256 VAPID key.", nameof(ecdsa));
        }
    }

    private static string EncodeUncompressedPublicPoint(ECParameters parameters)
    {
        if (
            parameters.Q.X is not { Length: CoordinateSize } x
            || parameters.Q.Y is not { Length: CoordinateSize } y
        )
        {
            throw new CryptographicException("Invalid P-256 public key coordinates.");
        }

        Span<byte> point = stackalloc byte[1 + CoordinateSize * 2];
        point[0] = 0x04;
        x.CopyTo(point[1..(1 + CoordinateSize)]);
        y.CopyTo(point[(1 + CoordinateSize)..]);
        return Base64Url.EncodeToString(point);
    }

    private static string ResolvePath(string path, string baseDirectory) =>
        Path.IsPathRooted(path) ? path : Path.GetFullPath(Path.Combine(baseDirectory, path));
}
