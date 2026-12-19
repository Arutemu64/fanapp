# Bootstrapping Fanapp configuration and application data

Keep local setup, deployment and demo data separate. For the [.NET migration](../../backend-dotnet/PLAN.md),
use Compose for local defaults, validate the deployed environment, then apply
reviewed migrations once per release. Let organizers own event settings after
the first insert. Keep demo data out of both startup and deployment.

## First priority: protect live voting

The [.NET demo command](../../backend-dotnet/FanFan.Api/Cli/DemoCommands.cs)
skips a populated schedule but still writes demo voting data and sets the
voting window to the next 24 hours. Running it tomorrow moves the window.
The [CLI dispatch](../../backend-dotnet/FanFan.Api/Cli/OperatorCli.cs) accepts
`demo seed` without checking the environment.

Restrict the command to disposable development databases. Reject other targets
before any writes. If a programme already exists, skip the whole operation.
Make reopening voting a separate explicit action. Extend the
[existing CLI test](../../backend-dotnet/FanFan.Tests/Features/Maintenance/RetentionAndCliTests.cs)
to advance the clock between runs and compare both timestamps and participant
records. Stable row counts alone miss this behavior.

## Environment configuration

- **Python checkout.** Keep [local bootstrap](../../backend/src/fanfan/main/bootstrap.py)
  file-based. It fills known placeholders, rejects missing required secrets
  in an existing file and validates a temporary file before publishing it.
  Keep key rotation separate. The [root recipes](../../justfile) already split
  setup, diagnosis, startup and optional demo data.
- **.NET checkout.** Keep the [separate development stack](../../backend-dotnet/README.md)
  and its [explicit Compose mappings](../../backend-dotnet/compose.yaml).
  [Compose interpolation](https://docs.docker.com/compose/how-tos/environment-variables/variable-interpolation/)
  gives shell values priority over the dotenv file. Adding a key to that file
  alone does not pass it to the API. For example, Compose supplies
  `Database__Password` to the API and `POSTGRES_PASSWORD` to PostgreSQL.
  Check for exported overrides before diagnosing a password mismatch.
- **Deployed API.** Keep nonsecret defaults in JSON. Inject credentials from
  the deployment secret manager and mount the VAPID private key read-only.
  [ASP.NET Core configuration](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/configuration/?view=aspnetcore-10.0)
  maps double underscores to section separators. Command-line values override
  environment variables, which override JSON. Keep the existing
  [startup validators](../../backend-dotnet/FanFan.Api/Bootstrap/FanFanOptionsRegistration.cs)
  and [eager options validation](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/configuration/options?view=aspnetcore-10.0#validateonstart).
  Report failing key names without logging values.

Run [production preflight](../../backend-dotnet/CONFIGURATION.md#staging-and-production-checklist)
with the release image, environment and mounts. The doctor requires a push key
even though startup permits it to be absent. Verify database and SMTP access
separately. A successful configuration check establishes neither.

## EF Core migrations and initial data

Prefer [reviewed SQL scripts](https://learn.microsoft.com/en-us/ef/core/managing-schemas/migrations/applying)
for production here. Apply them with a deployment identity so the API needs
no schema change privileges. Verify the target database explicitly. The
[design factory](../../backend-dotnet/FanFan.Api/Data/FanFanDbContextDesignFactory.cs)
uses a placeholder connection independent of the API environment.

Keep the [original festival defaults](../../backend-dotnet/FanFan.Api/Data/SeedData.cs)
fixed. Changing [model-managed data](https://learn.microsoft.com/en-us/ef/core/modeling/data-seeding#model-managed-data)
can generate updates that overwrite organizer edits. Use the
[settings API](../../backend-dotnet/README.md) for subsequent date changes.
Verify the singleton, reserved accounts and required permissions after migration.
Stop on an identity conflict or missing grant and require explicit repair.

The [development initializer](../../backend-dotnet/FanFan.Api/Data/DatabaseInitializer.cs)
checks for missing rows after `MigrateAsync` returns. Those checks only run
with startup migration enabled. Two instances can both observe a missing row
before either inserts it. Keep this path local and single-instance.

If deployments later need conditional inserts, use a single transactional
initializer after SQL deployment, or switch to an EF migration runner with
[`UseSeeding` and `UseAsyncSeeding`](https://learn.microsoft.com/en-us/ef/core/modeling/data-seeding).
EF runs those callbacks under its migration lock even when no migration is
pending. Implement both for tooling compatibility. SQL scripts cannot invoke
C# callbacks. Avoid automatic repair of privileged accounts on every restart.

## Acceptance checks for a disposable database

1. Start empty. Apply migrations and verify one settings row, both reserved
   identities and their expected grants. Check that no demo programme exists.
2. Change dates through the settings API. Repeat deployment and restart the
   API. Verify the same dates through `GET /config` and unchanged grants.
3. Remove a required row in the fixture. Verify that deployment identifies
   the missing record and leaves unrelated organizer data intact.
4. Repeat local setup with existing credentials. Compare file contents without
   printing them. Test a missing required secret separately and verify that
   setup fails without replacing the existing credentials.
