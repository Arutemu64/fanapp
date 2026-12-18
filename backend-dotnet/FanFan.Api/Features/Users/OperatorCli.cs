using System.Text;
using FanFan.Api.Common;
using FanFan.Api.Data;
using FanFan.Api.Features.Auth;
using FanFan.Api.Features.Sync;
using Microsoft.EntityFrameworkCore;

namespace FanFan.Api.Features.Users;

public static class OperatorCli
{
    public static bool IsCliInvocation(string[] args) =>
        args.Length > 0 && args[0] is "users" or "permissions" or "sync";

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
                _ => WriteUsageError(
                    stderr,
                    "Usage: users create <username> <email> [--role <role>] [--password <password>] | permissions <grant|revoke|list> <username> [<permission>] | sync <tcloud|cosplay2>"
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

    private static async Task<int> RunCreateUserAsync(
        IServiceProvider services,
        string[] args,
        TextReader reader,
        TextWriter stdout,
        bool hasExplicitReader,
        CancellationToken cancellationToken
    )
    {
        var (username, email, role, passwordOption) = ParseCreateUserArgs(args);

        if (!UsernameCatalog.IsValidFormat(username))
        {
            throw new ArgumentException(
                "username: must be 3-25 letters, digits or underscores starting with a letter.",
                nameof(args)
            );
        }

        UsernameCatalog.EnsureClean(username);

        var password = passwordOption ?? await ReadPasswordAsync(reader, stdout, hasExplicitReader);
        if (password.Length is < 10 or > 128)
        {
            throw new ArgumentException(
                "password: must be between 10 and 128 characters.",
                nameof(args)
            );
        }

        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        var hasher = scope.ServiceProvider.GetRequiredService<Argon2idHasher>();
        var clock = scope.ServiceProvider.GetRequiredService<TimeProvider>();

        var user = new UserEntity
        {
            Username = username,
            Email = email,
            HashedPassword = await hasher.HashAsync(password, cancellationToken),
            Role = UserRoles.ToWireValue(role),
        };

        await UsernameCatalog.InsertWithUniqueNumberAsync(db, user, clock, cancellationToken);
        stdout.WriteLine($"Created user {user.Username} ({user.Role}) with id {user.Id}");
        return 0;
    }

    private static (
        string Username,
        string Email,
        UserRole Role,
        string? Password
    ) ParseCreateUserArgs(string[] args)
    {
        string? username = null;
        string? rawEmail = null;
        var role = UserRole.Organizer;
        string? password = null;

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (arg == "--role")
            {
                if (i + 1 >= args.Length || !UserRoles.TryParse(args[++i], out role))
                {
                    throw new ArgumentException(
                        "role: expected one of visitor, participant, volunteer, organizer.",
                        nameof(args)
                    );
                }
            }
            else if (arg.StartsWith("--role=", StringComparison.Ordinal))
            {
                if (!UserRoles.TryParse(arg["--role=".Length..], out role))
                {
                    throw new ArgumentException(
                        "role: expected one of visitor, participant, volunteer, organizer.",
                        nameof(args)
                    );
                }
            }
            else if (arg == "--password")
            {
                if (i + 1 >= args.Length)
                {
                    throw new ArgumentException(
                        "password: missing value after --password.",
                        nameof(args)
                    );
                }

                password = args[++i];
            }
            else if (arg.StartsWith("--password=", StringComparison.Ordinal))
            {
                password = arg["--password=".Length..];
            }
            else if (!arg.StartsWith('-') && username is null)
            {
                username = arg;
            }
            else if (!arg.StartsWith('-') && rawEmail is null)
            {
                rawEmail = arg;
            }
            else
            {
                throw new ArgumentException($"Unexpected argument '{arg}'.", nameof(args));
            }
        }

        if (string.IsNullOrWhiteSpace(username))
        {
            throw new ArgumentException("username: required argument missing.", nameof(args));
        }

        if (!EmailNormalizer.TryNormalize(rawEmail, out var email))
        {
            throw new ArgumentException(
                "email: a valid sign-in address is required.",
                nameof(args)
            );
        }

        return (username, email, role, password);
    }

    private static async Task<string> ReadPasswordAsync(
        TextReader reader,
        TextWriter stdout,
        bool hasExplicitReader
    )
    {
        if (hasExplicitReader || Console.IsInputRedirected)
        {
            return await reader.ReadLineAsync()
                ?? throw new ArgumentException(
                    "password: no password supplied on standard input.",
                    nameof(reader)
                );
        }

        stdout.Write("Password: ");
        var first = ReadMaskedConsoleLine();
        stdout.WriteLine();
        stdout.Write("Repeat for confirmation: ");
        var second = ReadMaskedConsoleLine();
        stdout.WriteLine();

        if (!string.Equals(first, second, StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "password: the two entered values do not match.",
                nameof(reader)
            );
        }

        return first;
    }

    private static string ReadMaskedConsoleLine()
    {
        var buffer = new StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter)
            {
                return buffer.ToString();
            }

            if (key.Key == ConsoleKey.Backspace)
            {
                if (buffer.Length > 0)
                {
                    buffer.Length--;
                }

                continue;
            }

            if (!char.IsControl(key.KeyChar))
            {
                buffer.Append(key.KeyChar);
            }
        }
    }

    private static async Task<int> RunGrantPermissionAsync(
        IServiceProvider services,
        string username,
        string rawPermission,
        TextWriter stdout,
        CancellationToken cancellationToken
    )
    {
        var permissionWire = ParseCliPermission(rawPermission);
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();
        var clock = scope.ServiceProvider.GetRequiredService<TimeProvider>();

        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
        var user = await FindUserLockedByUsernameAsync(db, username, cancellationToken);
        var exists = await db.UserPermissions.AnyAsync(
            p => p.UserId == user.Id && p.Permission == permissionWire,
            cancellationToken
        );
        if (exists)
        {
            stdout.WriteLine($"{username} already has {permissionWire}, nothing to do");
            return 0;
        }

        db.UserPermissions.Add(
            new UserPermissionEntity
            {
                UserId = user.Id,
                Permission = permissionWire,
                CreatedAt = clock.GetUtcNow(),
            }
        );
        await db.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);

        stdout.WriteLine($"Granted {permissionWire} to {username}");
        return 0;
    }

    private static async Task<int> RunRevokePermissionAsync(
        IServiceProvider services,
        string username,
        string rawPermission,
        TextWriter stdout,
        CancellationToken cancellationToken
    )
    {
        var permissionWire = ParseCliPermission(rawPermission);
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();

        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
        var user = await FindUserLockedByUsernameAsync(db, username, cancellationToken);
        var deleted = await db
            .UserPermissions.Where(p => p.UserId == user.Id && p.Permission == permissionWire)
            .ExecuteDeleteAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);

        if (deleted > 0)
        {
            stdout.WriteLine($"Revoked {permissionWire} from {username}");
        }
        else
        {
            stdout.WriteLine($"{username} does not have {permissionWire}, nothing to do");
        }

        return 0;
    }

    private static async Task<int> RunListPermissionsAsync(
        IServiceProvider services,
        string username,
        TextWriter stdout,
        CancellationToken cancellationToken
    )
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<FanFanDbContext>();

        var lower = username.ToLowerInvariant();
        var user = await db
            .Users.FromSql($"SELECT * FROM \"Users\" WHERE lower(\"Username\") = {lower}")
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundException(ErrorCodes.UserNotFound);

        var grants = await db
            .UserPermissions.AsNoTracking()
            .Where(p => p.UserId == user.Id)
            .OrderBy(p => p.Permission)
            .Select(p => p.Permission)
            .ToListAsync(cancellationToken);

        if (grants.Count == 0)
        {
            stdout.WriteLine($"{username} has no permissions");
            return 0;
        }

        foreach (var grant in grants)
        {
            stdout.WriteLine(grant);
        }

        return 0;
    }

    private static async Task<int> RunSyncTcloudAsync(
        IServiceProvider services,
        TextWriter stdout,
        CancellationToken cancellationToken
    )
    {
        await using var scope = services.CreateAsyncScope();
        var sync = scope.ServiceProvider.GetRequiredService<SyncExecutor>();
        var ok = await sync.ExecuteTicketsSyncAsync(
            runId: null,
            UserEntity.SystemUserId,
            cancellationToken
        );
        if (!ok)
        {
            return 1;
        }

        stdout.WriteLine("TicketsCloud sync finished");
        return 0;
    }

    private static async Task<int> RunSyncCosplay2Async(
        IServiceProvider services,
        TextWriter stdout,
        CancellationToken cancellationToken
    )
    {
        await using var scope = services.CreateAsyncScope();
        var sync = scope.ServiceProvider.GetRequiredService<SyncExecutor>();
        var ok = await sync.ExecuteCosplaySyncAsync(
            runId: null,
            UserEntity.SystemUserId,
            cancellationToken
        );
        if (!ok)
        {
            return 1;
        }

        stdout.WriteLine("Cosplay2 sync finished");
        return 0;
    }

    private static string ParseCliPermission(string raw)
    {
        if (!Permissions.TryParse(raw, out var parsed))
        {
            throw new ArgumentException($"permission: unknown value '{raw}'.", nameof(raw));
        }

        return Permissions.ToWireValue(parsed);
    }

    private static async Task<UserEntity> FindUserLockedByUsernameAsync(
        FanFanDbContext db,
        string username,
        CancellationToken cancellationToken
    )
    {
        var lower = username.ToLowerInvariant();
        return await db
            .Users.FromSql(
                $"SELECT * FROM \"Users\" WHERE lower(\"Username\") = {lower} FOR UPDATE"
            )
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new NotFoundException(ErrorCodes.UserNotFound);
    }

    private static int WriteUsageError(TextWriter stderr, string message)
    {
        stderr.WriteLine(message);
        return 2;
    }
}
