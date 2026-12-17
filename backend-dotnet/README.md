# Run the .NET foundation locally

Batch 1 serves `GET /debug/health`, `GET /config` and the settings routes.
The session handler rejects anonymous settings requests. Only tests supply an
organizer identity until Batch 2. Python still serves the rest of the product.

## Start a disposable stack

Run these commands from `backend-dotnet` with Docker Compose.

```sh
docker compose up --build --wait
curl --fail --retry 5 --retry-all-errors --retry-delay 2 http://127.0.0.1:18080/config
curl --fail http://127.0.0.1:18080/openapi/v1.json
```

Compose starts an isolated PostgreSQL 19 database. EF applies migrations and seeds
the festival settings on startup. The API listens on loopback. Keep the local
credentials in this stack. Never point it at the Python database. Inspect failures
with `docker compose logs api db`. Use `docker compose down --volumes` to discard
the development database.

Compose reads optional overrides from `.env` in this directory. Copy
[.env.example](.env.example) to change the disposable password or public URL.
The [Compose file](compose.yaml) passes only those overrides to the containers.
Recreate the disposable database when changing its initial password.

## Configure a host process

Use a dedicated PostgreSQL database. The Compose database has no published port.
From `backend-dotnet`, set the password with [User Secrets](https://learn.microsoft.com/en-us/aspnet/core/security/app-secrets?view=aspnetcore-11.0)
and run the API in Development. Replace the sample password with your local one.
User Secrets live outside the checkout and are unencrypted.

```powershell
dotnet user-secrets set "Database:Password" "local-only" --project FanFan.Api
$env:DOTNET_ENVIRONMENT = 'Development'
dotnet run --project FanFan.Api
```

Development uses `127.0.0.1:5432`, user `fanfan` and database `fanfan_dotnet`.
It applies migrations on startup, serves OpenAPI and allows HTTP cookies.
Set `Database__MigrateOnStartup=false` to skip migrations. Override connection
fields with `Database__Host`, `Database__Port`, `Database__Name` and `Database__User`.

The API uses [ASP.NET Core configuration](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/configuration/?view=aspnetcore-11.0).
Command-line arguments override environment variables, then Development user
secrets, environment-specific JSON and [base settings](FanFan.Api/appsettings.json).
The API never opens a dotenv file. Use double underscores between sections
and numeric indices for lists, such as `Web__CorsAllowOrigins__0`.
Relative push key paths resolve from the API content root. Use absolute
`Push__PrivateKeyPath` and `Push__PublicKeyPath` for mounted keys.

## Configure staging and production

Set `DOTNET_ENVIRONMENT` to `Staging` or `Production` (the host default).
Both default to secure cookies, JSON logs and no startup migrations.
Run migrations separately. Set `Web__PublicUrl` to the public site URL and
supply `Database__Name`, `Database__Password`, `Mail__Host`, `Mail__Port`,
`Mail__Username`, `Mail__Password` and `Mail__Sender`. Inject credentials
through the deployment secret manager. Startup validates these settings
before applying any migrations. Keep credentials out of tracked JSON files.

## Check the frontend

From `frontend`, run in PowerShell with the Compose stack running.

```powershell
$env:PUBLIC_SITE_URL = 'http://127.0.0.1:15173'
$env:VITE_API_PROXY_TARGET = 'http://127.0.0.1:18080'
pnpm dev --host 127.0.0.1 --port 15173 --strictPort
```

Open the home page in a fresh browser profile. Check that the network response
for `/api/config` has status 200 and includes `deployment.timezone`.
Other features can return 404 during the migration.

## Check code and verify the contract

Install the SDK in [global.json](global.json). From `backend-dotnet`, run the
same checks as CI for the API and tests.

```sh
mise install editorconfig-checker
editorconfig-checker
dotnet build FanFan.slnx --configuration Release -warnaserror
dotnet format FanFan.slnx --no-restore --verify-no-changes
```

EditorConfig Checker checks tracked files under `backend-dotnet`.
The build checks nullable references and treats warnings as errors.
It uses the [C# version for the target framework](https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/configure-language-version).
Run [`dotnet format FanFan.slnx`](https://learn.microsoft.com/en-us/dotnet/core/tools/dotnet-format)
to apply automatic fixes, then review the diff and rerun the checks.

Start Docker and use the Release build from the previous step.

```sh
dotnet tool restore
dotnet test FanFan.slnx --configuration Release --no-build
dotnet ef migrations has-pending-model-changes --project FanFan.Api --configuration Release --no-build
```

The [integration tests](FanFan.Tests/SettingsTests.cs) use a disposable database
and a [test host](https://learn.microsoft.com/en-us/aspnet/core/test/integration-tests).
The [contract test](FanFan.Tests/OpenApiContractTests.cs) compares four operations
and six models, including required fields, nullability, PATCH limits and response
schema references, against the
[reference contract](../shared/openapi/openapi.json). Keep the complete client
until the [inventory](INVENTORY.md) is covered.

See the [migration plan](PLAN.md) for the remaining work.
