using FanFan.Api.Common;

namespace FanFan.Api.Cli;

public static partial class OperatorCli
{
    public static bool IsStandaloneCommand(string[] args) =>
        args.Length > 0 && args[0] is "bootstrap" or "generate-vapid" or "doctor";

    public static bool IsCliInvocation(string[] args) =>
        args.Length > 0 && args[0] is "users" or "permissions" or "sync" or "demo";

    public static int RunStandalone(
        IConfiguration configuration,
        IHostEnvironment environment,
        string[] args,
        TextWriter? output = null,
        TextWriter? error = null
    )
    {
        var stdout = output ?? Console.Out;
        var stderr = error ?? Console.Error;

        try
        {
            return args switch
            {
                ["bootstrap", .. var rest] => RunBootstrap(environment, rest, stdout, stderr),
                ["generate-vapid", .. var rest] => RunGenerateVapid(rest, stdout, stderr),
                ["doctor", .. var rest] => RunDoctor(
                    configuration,
                    environment,
                    rest,
                    stdout,
                    stderr
                ),
                _ => WriteUsageError(
                    stderr,
                    "Usage: bootstrap [directory] | generate-vapid [output-directory] | doctor [--production] [--secrets-dir <dir>]"
                ),
            };
        }
        catch (Exception ex)
            when (ex
                    is InvalidOperationException
                        or ArgumentException
                        or IOException
                        or UnauthorizedAccessException
                        or System.Security.Cryptography.CryptographicException
            )
        {
            stderr.WriteLine($"Error: {ex.Message}");
            return 1;
        }
    }

    public static async Task<int> RunAsync(
        IServiceProvider services,
        string[] args,
        TextReader? input = null,
        TextWriter? output = null,
        TextWriter? error = null,
        CancellationToken cancellationToken = default
    )
    {
        var reader = input ?? Console.In;
        var stdout = output ?? Console.Out;
        var stderr = error ?? Console.Error;

        try
        {
            return args switch
            {
                ["users", "create", .. var rest] => await RunCreateUserAsync(
                    services,
                    rest,
                    reader,
                    stdout,
                    input is not null,
                    cancellationToken
                ),
                ["permissions", "grant", var username, var permission] =>
                    await RunGrantPermissionAsync(
                        services,
                        username,
                        permission,
                        stdout,
                        cancellationToken
                    ),
                ["permissions", "revoke", var username, var permission] =>
                    await RunRevokePermissionAsync(
                        services,
                        username,
                        permission,
                        stdout,
                        cancellationToken
                    ),
                ["permissions", "list", var username] => await RunListPermissionsAsync(
                    services,
                    username,
                    stdout,
                    cancellationToken
                ),
                ["sync", "tcloud"] => await RunSyncTcloudAsync(services, stdout, cancellationToken),
                ["sync", "cosplay2"] => await RunSyncCosplay2Async(
                    services,
                    stdout,
                    cancellationToken
                ),
                ["demo", "seed"] => await RunDemoSeedAsync(services, stdout, cancellationToken),
                _ => WriteUsageError(
                    stderr,
                    "Usage: users create <username> <email> [--role <role>] [--password <password>] | permissions <grant|revoke|list> <username> [<permission>] | sync <tcloud|cosplay2> | demo seed | generate-vapid [dir] | doctor [--production] [--secrets-dir <dir>]"
                ),
            };
        }
        catch (AppException ex)
        {
            stderr.WriteLine($"Error: {ex.Code}");
            return 1;
        }
        catch (ArgumentException ex)
        {
            stderr.WriteLine($"Error: {ex.Message}");
            return 1;
        }
    }
}
