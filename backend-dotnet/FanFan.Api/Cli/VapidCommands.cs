using System.Security.Cryptography;
using System.Text;
using FanFan.Api.Configuration;

namespace FanFan.Api.Cli;

public static partial class OperatorCli
{
    public const string VapidPrivateKeyFileName = "private_key.pem";

    private static int RunGenerateVapid(string[] args, TextWriter stdout, TextWriter stderr)
    {
        if (args.Length > 1)
        {
            return WriteUsageError(stderr, "Usage: generate-vapid [output-directory]");
        }

        var directory = args.Length == 1 ? args[0] : "secrets";
        var fullDir = Path.GetFullPath(directory);
        var applicationServerKey = WriteVapidKey(fullDir);
        stdout.WriteLine($"key written to {Path.Combine(fullDir, VapidPrivateKeyFileName)}");
        stdout.WriteLine($"application_server_key={applicationServerKey}");
        return 0;
    }

    public static string WriteVapidKey(string directory)
    {
        var privatePath = Path.Combine(directory, VapidPrivateKeyFileName);
        if (File.Exists(privatePath))
        {
            throw new InvalidOperationException(
                "VAPID private key already exists. Remove it explicitly before generating a new one."
            );
        }

        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var privatePem = ecdsa.ExportPkcs8PrivateKeyPem();
        var applicationServerKey = VapidKeyReader.DeriveApplicationServerKeyFromPrivatePem(
            privatePem
        );

        CreateRestrictedDirectory(directory);
        PublishSecret(privatePath, Encoding.UTF8.GetBytes(privatePem));
        return applicationServerKey;
    }

    private static bool HasGroupOrOtherAccess(string path)
    {
        var mode = File.GetUnixFileMode(path);
        var groupOrOther =
            UnixFileMode.GroupRead
            | UnixFileMode.GroupWrite
            | UnixFileMode.GroupExecute
            | UnixFileMode.OtherRead
            | UnixFileMode.OtherWrite
            | UnixFileMode.OtherExecute;
        return (mode & groupOrOther) != UnixFileMode.None;
    }

    private static void CreateRestrictedDirectory(string directory)
    {
        if (Directory.Exists(directory))
        {
            return;
        }

        Directory.CreateDirectory(
            directory,
            UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
        );
    }

    private static void PublishSecret(string path, byte[] contents)
    {
        var temporary = path + "." + Path.GetRandomFileName();
        try
        {
            WriteExclusiveFile(temporary, contents);
            File.Move(temporary, path);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private static void WriteExclusiveFile(string path, byte[] contents)
    {
        var options = new FileStreamOptions
        {
            Mode = FileMode.CreateNew,
            Access = FileAccess.Write,
            Share = FileShare.None,
            UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite,
        };

        using var stream = new FileStream(path, options);
        stream.Write(contents);
    }
}
