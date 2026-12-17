# FAN FAN backend (ASP.NET Core)

This is the **experimental backend** for the FAN FAN convention app. We're
rebuilding the API in C# with ASP.NET Core and PostgreSQL. The
[Python backend](../backend/) remains the reference for how the app should behave.

Development is in progress. Some frontend features still depend on Python.
See the [migration plan](PLAN.md) for milestones and the
[feature inventory](INVENTORY.md) for the scope of the rewrite.

## Run locally with Docker

Start Docker with Compose v2 and run these commands from `backend-dotnet/`.
Docker builds the API and starts a separate PostgreSQL database. You don't
need the .NET SDK for this setup.

```sh
docker compose up --build --wait
curl --fail --retry 5 --retry-all-errors --retry-delay 2 http://127.0.0.1:18080/debug/health
```

Expect `{"status":"healthy"}` once the server responds. This checks the API
process only. In Development, the [OpenAPI document](http://127.0.0.1:18080/openapi/v1.json)
lists the available routes and their request and response formats.

The API applies database migrations on startup in Development. **Keep the
development database separate from the Python database.** To override the
local password or public URL, copy [.env.example](.env.example) to `.env`
beside [compose.yaml](compose.yaml). Changing the initial password requires
recreating the disposable database.

- Inspect startup failures with `docker compose logs api db`.
- Stop the stack with `docker compose stop`.
- Remove the stack and delete its local data with `docker compose down --volumes`.

## Follow a request through the code

1. [Program.cs](FanFan.Api/Program.cs) starts the server and connects HTTP
   routes to their handlers. Look for the `Map…Endpoints()` calls near the end.
2. [Common/](FanFan.Api/Common/) contains code shared across routes, including
   authorization, input validation and error responses.
3. [Features/](FanFan.Api/Features/) groups code by feature. Start with the
   feature's `*Endpoints.cs` file to find the handler for a URL. Follow the
   service call to see the business logic. Files named `*Dtos.cs` describe
   the data the API accepts or returns.
4. [Data/](FanFan.Api/Data/) contains the database models and migrations.
   Services use [FanFanDbContext](FanFan.Api/Data/FanFanDbContext.cs) to read
   and write PostgreSQL data through Entity Framework Core (EF).

## Build and test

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

[FanFan.Tests](FanFan.Tests/) covers configuration, HTTP behavior and API
compatibility. The [contract tests](FanFan.Tests/OpenApiContractTests.cs)
compare implemented routes and models with the [reference OpenAPI document](../shared/openapi/openapi.json).
Keep the frontend client generated from the full reference while the migration
is in progress.

## Run the API without Docker Compose

Install the same SDK and create a dedicated PostgreSQL database named
`fanfan_dotnet` owned by `fanfan`. The Compose database has no published port.
From `backend-dotnet`, set the password with [User Secrets](https://learn.microsoft.com/en-us/aspnet/core/security/app-secrets?view=aspnetcore-11.0)
and run the API in Development from PowerShell. Replace the sample password with your local one.
User Secrets live outside the checkout and are unencrypted.

```powershell
dotnet user-secrets set "Database:Password" "local-only" --project FanFan.Api
$env:DOTNET_ENVIRONMENT = 'Development'
dotnet run --project FanFan.Api -- --urls http://127.0.0.1:18080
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

Open the home page in a fresh browser profile. In the browser's Network tab,
check requests under `/api/` against the routes in the local OpenAPI document.
Routes that haven't been ported yet can return HTTP 404. Protected routes
can return HTTP 401 while [session authentication](FanFan.Api/Common/AuthorizationInfrastructure.cs)
is still a placeholder.
