using System.CommandLine;
using FanFan.Api.Common;
using FanFan.Api.Data;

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

        var directory = new Argument<string?>("directory") { Arity = ArgumentArity.ZeroOrOne };
        var bootstrap = new Command("bootstrap") { directory };
        bootstrap.SetAction(result =>
            RunBootstrap(environment, result.GetValue(directory) ?? "..", stdout)
        );
        var outputDirectory = new Argument<string?>("output-directory")
        {
            Arity = ArgumentArity.ZeroOrOne,
        };
        var vapid = new Command("generate-vapid") { outputDirectory };
        vapid.SetAction(result =>
            RunGenerateVapid(result.GetValue(outputDirectory) ?? "secrets", stdout)
        );
        var production = new Option<bool>("--production");
        var secrets = new Option<string?>("--secrets-dir");
        var doctor = new Command("doctor") { production, secrets };
        doctor.SetAction(result =>
            RunDoctor(
                configuration,
                environment,
                result.GetValue(production),
                result.GetValue(secrets),
                stdout
            )
        );

        try
        {
            var parsed = Parse(new RootCommand { bootstrap, vapid, doctor }, args);
            var exitCode = parsed.Invoke(Invocation(stdout, stderr));
            return parsed.Errors.Count == 0 ? exitCode : 2;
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
        var stdout = output ?? Console.Out;
        var stderr = error ?? Console.Error;
        var create = new Command("create")
        {
            new Argument<string>("username"),
            new Argument<string>("email"),
            new Option<string>("--role"),
            new Option<string>("--password"),
        };
        create.SetAction(
            (result, ct) =>
                RunCreateUserAsync(
                    services,
                    result,
                    input ?? Console.In,
                    stdout,
                    input is not null,
                    ct
                )
        );

        var tickets = new Command("tcloud");
        tickets.SetAction((_, ct) => RunSyncAsync(services, SyncSource.Tcloud, stdout, ct));
        var cosplay = new Command("cosplay2");
        cosplay.SetAction((_, ct) => RunSyncAsync(services, SyncSource.Cosplay2, stdout, ct));
        var seed = new Command("seed");
        seed.SetAction((_, ct) => RunDemoSeedAsync(services, stdout, ct));
        var root = new RootCommand
        {
            new Command("users") { create },
            PermissionCommands(services, stdout),
            new Command("sync") { tickets, cosplay },
            new Command("demo") { seed },
        };

        try
        {
            var parsed = Parse(root, args);
            var exitCode = await parsed.InvokeAsync(Invocation(stdout, stderr), cancellationToken);
            return parsed.Errors.Count > 0 && parsed.CommandResult.Command != create ? 2 : exitCode;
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

    private static Command PermissionCommands(IServiceProvider services, TextWriter stdout)
    {
        Command Change(
            string name,
            Func<IServiceProvider, string, string, TextWriter, CancellationToken, Task<int>> execute
        )
        {
            var username = new Argument<string>("username");
            var permission = new Argument<string>("permission");
            var command = new Command(name) { username, permission };
            command.SetAction(
                (args, ct) =>
                    execute(
                        services,
                        args.GetRequiredValue(username),
                        args.GetRequiredValue(permission),
                        stdout,
                        ct
                    )
            );
            return command;
        }

        var user = new Argument<string>("username");
        var list = new Command("list") { user };
        list.SetAction(
            (args, ct) => RunListPermissionsAsync(services, args.GetRequiredValue(user), stdout, ct)
        );
        return new Command("permissions")
        {
            Change("grant", RunGrantPermissionAsync),
            Change("revoke", RunRevokePermissionAsync),
            list,
        };
    }

    // Passwords starting with @ are literal values, never response files.
    private static ParseResult Parse(RootCommand root, string[] args) =>
        root.Parse(args, new ParserConfiguration { ResponseFileTokenReplacer = null });

    private static InvocationConfiguration Invocation(TextWriter stdout, TextWriter stderr) =>
        new()
        {
            Output = stdout,
            Error = stderr,
            EnableDefaultExceptionHandler = false,
        };
}
