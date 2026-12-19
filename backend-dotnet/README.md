# FAN FAN backend (ASP.NET Core)

This is the **experimental backend** for the FAN FAN convention app. We're
rebuilding the API in C# with ASP.NET Core and PostgreSQL. The
[Python backend](../backend/) remains the reference for how the app should behave.

The API serves health, configuration, settings, authentication, current
account, schedule, tickets, user administration, voting, quest, notifications,
push subscriptions, feedback, external sync and webhook routes, plus the live
event stream. All 80 OpenAPI operations, 77 error codes and 14 permissions
from [INVENTORY.md](INVENTORY.md) have .NET counterparts.

Development is in progress. Full-stack verification (Batch 9) and deployment
cutover (Batch 10) remain before retiring Python.
See the [migration plan](PLAN.md) for milestones and the
[feature inventory](INVENTORY.md) for the scope of the rewrite.

## Background jobs and live events

[ADR-0060](../docs/adr/0060-dotnet-jobs.md) explains the choice of Wolverine.
[ADR-0062](../docs/adr/0062-dotnet-infrastructure.md) covers provider retries, key storage, notification HTML and Sentry.
`Program.cs` registers the worker and one PostgreSQL listener per API process.
Allow Wolverine to initialize its own `jobs` schema in the isolated database.
The worker schedules daily removal of expired auth codes and retries failed
jobs after 1, 2 and 4 seconds before moving them to dead-letter storage.

`SettingsService` saves a public configuration change and its message in the
same transaction. It flushes messages after commit. The handler publishes
`config_updated` on `fanfan_live`. The frontend refetches the current state,
so repeated or delayed signals are safe. Changes to private settings stay silent.

Run `curl -N http://127.0.0.1:18080/events` to see the handshake and 15-second
heartbeats. Update a public setting from an organizer session to see a live
event. The API closes streams on listener loss or queue overflow. On reconnect
the frontend invalidates its queries. PostgreSQL carries only public signals and notification `batch_id` notices;
`LiveEvents` re-reads notifications by batch ID and sends private events only
to matching connected recipients.

## Set dates for a festival edition

Use an organizer account with settings management permission. Check
`GET /settings` first. Send both dates in one `PATCH /settings` request
so the new start is checked against the new end. Include the UTC offset.
For example, the following request body sets an edition in Moscow.

```json
{
  "festival_starts_at": "2028-04-08T10:00:00+03:00",
  "festival_ends_at": "2028-04-08T20:00:00+03:00"
}
```

Expect HTTP 204 and verify the dates with `GET /config`. An end time at or
before the start is rejected. This update preserves quest rules, voting
times, stage settings and ticket role mappings. Review them separately
for each edition.

[FestivalSettingsEntity](FanFan.Api/Data/Entities/FestivalSettingsEntity.cs)
maps to the existing PostgreSQL `app_settings` row. [SeedData](FanFan.Api/Data/SeedData.cs)
keeps the original March 2027 dates for first installs and recovery of a
missing row when startup migrations are enabled. Leave that baseline fixed.
Changing [EF model-managed data](https://learn.microsoft.com/en-us/ef/core/modeling/data-seeding#model-managed-data)
can generate a migration that overwrites organizer changes.

## Schedule and stage management

[ScheduleEndpoints](FanFan.Api/Features/Schedule/ScheduleEndpoints.cs) maps
the public programme, staff controls and signed-in users' reminder subscriptions.
The public response includes a strong ETag. Event positions count only
unskipped performances. A block heading can be a move destination.

- Grant `schedule:setup` to import the [template](../frontend/static/schedule-template.xlsx)
  and edit timings. Upload an `.xlsx` file of at most 5 MiB. ExcelDataReader reads
  shared and inline strings and stored cell values from the first sheet.
  Use numeric cells for `number` and `duration_seconds`. Date and time formats
  produce an `invalid_number` error with the row and column.
  It never evaluates formulas. Each expanded XML part is limited to
  8,388,608 characters.
- Import replaces the programme. Numbered performances keep their IDs,
  stage state and subscriptions. Headings match by title. Numberless rows
  get new IDs each time. Removing an entry deletes its subscriptions and
  changes that reference it. Validation finishes before any writes.
- Grant `schedule:manage` to move, skip or restore an event, set or clear
  the current event, and review or undo changes. Undoing a current-event
  change returns 409 if the current event has since changed.

[ScheduleEditor](FanFan.Api/Features/Schedule/ScheduleEditor.cs) serializes
writes with a PostgreSQL transaction advisory lock, including the first
import. Integer sort keys stay private. A deferred unique constraint lets
rows exchange places in one [EF transaction](https://learn.microsoft.com/en-us/ef/core/saving/transactions).
The editor checks for a retry before enforcing the announcement cooldown.
The audit record and Wolverine message commit together. The worker sends
`schedule_updated` and the browser reads the latest programme. Only a
changeover change triggers `config_updated` from the schedule settings.

Each announced change reserves a mailing ID. Undo removes the change and
queues its mailing ID for retraction. `ScheduleUpdatedHandler` delivers
subscriber reminders, global announcements and editor notices, and retracts
notifications when undone.

`POST /webhooks/festengine` uses `StandardWebhooks.StandardWebhooks` to verify
the original UTF-8 body and the integer-second timestamp against UTC (±300 s).
A missing or invalid `FestEngine:WebhookSecret` or failed verification returns 404. FanFan separately drops `row.show` and `row.play` cues older than 60 s
and executes stage actions as `@festengine-bot` through `ScheduleEditor`.

## Tickets, user administration and TicketsCloud sync

[TicketEndpoints](FanFan.Api/Features/Tickets/TicketEndpoints.cs) serves
self-service barcode linking (`POST /me/ticket`), ticket listing, idempotent
UUIDv7 batch generation (`POST /ticket-batches`), event-to-role mapping and the
secret-path TicketsCloud webhook (`POST /webhooks/tcloud/{token}`).

- `FAN-` barcodes fold lowercase and `I`/`L`/`O` confusables after trying an
  exact lookup. Linking locks the user and ticket rows so concurrent claims
  pick one winner. `GET /me` returns the linked ticket summary.
- The webhook compares SHA-256 hashes of the incoming and configured tokens
  with `FixedTimeEquals` and returns `404` on mismatch. Extra webhook JSON
  fields are ignored.
- [UserAdminEndpoints](FanFan.Api/Features/Users/UserAdminEndpoints.cs)
  separates `users:read`, `users:manage` (role changes and idempotent ticket
  unlink) and `*` (granting and revoking non-wildcard permissions). Unlinking
  leaves the user's role unchanged; Batch 6 will delete associated votes here.
- [SyncEndpoints](FanFan.Api/Features/Sync/SyncEndpoints.cs) queues sync runs
  with Wolverine under a partial unique index and a session-level PostgreSQL
  advisory lock. `SyncRunTracker` reaps runs older than 30 minutes and sends
  `sync_run_updated` over `fanfan_live`. Set `Scheduler__SyncTcloudCron` to
  enable recurring syncs, or run `dotnet FanFan.Api.dll sync tcloud`.

## Run locally with Docker

For a fresh local stack with push keys, install the pinned .NET SDK, Docker
Compose v2 and `just`. Run these commands **from this directory**. The root
recipes target Python.

```sh
just bootstrap
just doctor
just dev
```

[Bootstrap](FanFan.Api/Cli/BootstrapCommands.cs) creates local secrets without
Docker or a database. [Doctor](FanFan.Api/Cli/DoctorCommands.cs) builds the
image and verifies the mounted key and Compose settings. Run `just demo`
only on a disposable database. It resets the voting window even if the
schedule already exists. See [local credentials](CONFIGURATION.md#local-credentials)
before using an existing database or recovering missing files.

For a Docker-only setup without the push key, use the base stack instead.

Start Docker with Compose v2 and run these commands from `backend-dotnet/`.
Docker builds the API and starts a separate PostgreSQL database. You don't
need the .NET SDK for this setup.

```sh
docker compose up --build --wait
curl --fail --retry 5 --retry-all-errors --retry-delay 2 http://127.0.0.1:18080/debug/health
```

Expect `{"status":"healthy"}` once the server responds. This runs the registered
ASP.NET Core health checks. In Development, the [OpenAPI document](http://127.0.0.1:18080/openapi/v1.json)
lists the available routes and their request and response formats.

The API applies database migrations on startup in Development. **Keep the
development database separate from the Python database.** To override the
local password, ALTCHA HMAC key or public URL, copy [.env.example](.env.example) to `.env`
beside [compose.yaml](compose.yaml). Changing the initial password requires
recreating the disposable database.

- Inspect startup failures with `docker compose logs api db`.
- Stop the stack with `docker compose stop`.
- Remove the stack and delete its local data with `docker compose down --volumes`.

## Follow a request through the code

1. [Program.cs](FanFan.Api/Program.cs) starts the server and connects HTTP
   routes to their handlers. Look for the `Map…Endpoints()` calls near the end.
   [Bootstrap/](FanFan.Api/Bootstrap/) groups service registrations, OpenAPI
   transformers and HTTP middleware. Keep options and their validators in
   [Configuration/](FanFan.Api/Configuration/).
2. [Common/](FanFan.Api/Common/) contains code shared across routes, including
   authorization, input validation and error responses.
3. [Features/](FanFan.Api/Features/) groups code by feature. Start with the
   feature's `*Endpoints.cs` file to find the handler for a URL. Follow the
   service call to see the business logic. Files named `*Dtos.cs` describe
   the data the API accepts or returns. Keep endpoint-specific OpenAPI
   responses and schema adjustments in the feature. Use
   [operation transformers](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/openapi/customize-openapi?view=aspnetcore-11.0)
   through `WithContract` for custom responses.
4. [Data/](FanFan.Api/Data/) contains the database models and migrations.
   Services use [FanFanDbContext](FanFan.Api/Data/FanFanDbContext.cs) to read
   and write PostgreSQL data through Entity Framework Core (EF).
   [Entities/](FanFan.Api/Data/Entities/) holds the stored types.
   [Configurations/](FanFan.Api/Data/Configurations/) holds their
   [EF mappings](https://learn.microsoft.com/en-us/ef/core/modeling/).
5. [Jobs/](FanFan.Api/Jobs/) configures Wolverine queues, schedules and retries.
   Feature folders hold the handlers. Keep existing message namespaces stable
   so workers can read persisted messages. Stage commands before the final
   EF save, commit the transaction, then flush the outbox. Release builds use
   `TypeLoadMode.Static` with pre-generated handlers in
   `FanFan.Api/Internal/Generated/`. Regenerate them after changing, renaming or
   removing handlers (clearing the old files first avoids compile errors from
   stale generated wrappers):
   `rm -rf FanFan.Api/Internal/Generated && DOTNET_ENVIRONMENT=Development Database__Password=codegen-only dotnet run --project FanFan.Api --no-launch-profile -- codegen write`.
6. [Cli/](FanFan.Api/Cli/) uses System.CommandLine to dispatch operator commands.
   Append `--help` to a command such as `doctor` or `users create` to see its
   arguments. Response files are disabled so values starting with `@` stay literal.

See [ADR-0063](../docs/adr/0063-dotnet-library-boundaries.md) for the library
choices and compatibility checks for imports, authentication, sync and tests.

## Build and test

Install the SDK in [global.json](global.json). From `backend-dotnet`, run the
same checks as CI for the API and tests.

```sh
mise install editorconfig-checker
editorconfig-checker
dotnet tool restore
dotnet csharpier check .
dotnet build FanFan.slnx --configuration Release -warnaserror
dotnet format style FanFan.slnx --no-restore --verify-no-changes
dotnet format analyzers FanFan.slnx --no-restore --verify-no-changes
```

CI also checks Markdown and YAML in the separate **Root files** job.
After editing these files, run `just root-lint` from the repository root
with the frontend dependencies installed. If Prettier flags a file, format
only the reported paths and rerun the check. For example, after changing
the inventory table, run these commands from the repository root.

```sh
frontend/node_modules/.bin/prettier --write backend-dotnet/INVENTORY.md
just root-lint
```

EditorConfig Checker checks tracked files under `backend-dotnet`.
[CSharpier](https://csharpier.com/) owns whitespace and line wrapping; run
`dotnet csharpier format .` to reformat files (EF migrations and generated
Wolverine handlers are excluded in [`.csharpierignore`](.csharpierignore)).
The build checks nullable references, runs built-in .NET analyzers and
`Meziantou.Analyzer`, and treats warnings as errors.
It uses the [C# version for the target framework](https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/configure-language-version).
Run [`dotnet format style`](https://learn.microsoft.com/en-us/dotnet/core/tools/dotnet-format)
or `dotnet format analyzers` for non-whitespace automatic fixes, then run
`dotnet csharpier format .` and rerun the checks.

Start Docker and use the Release build from the previous step. Run from
`backend-dotnet` so the SDK picks up the
[Microsoft.Testing.Platform runner](https://learn.microsoft.com/en-us/dotnet/core/tools/dotnet-test-mtp)
in `global.json`. The test project uses xUnit v3 with MTP v2.

```sh
dotnet tool restore
dotnet test --solution FanFan.slnx --configuration Release --no-build
dotnet ef migrations has-pending-model-changes --project FanFan.Api --configuration Release --no-build
rm -rf FanFan.Api/Internal/Generated
DOTNET_ENVIRONMENT=Development Database__Password=codegen-only dotnet run --project FanFan.Api --no-launch-profile -- codegen write
```

[FanFan.Tests](FanFan.Tests/) covers configuration, HTTP behavior and API
compatibility. For a database test, inject `PostgresFixture database` into the
test class constructor. Start the test with
`await using var app = await database.CreateAppAsync();`. Use the same app for
every request and service scope in that test. Use `app.WithWebHostBuilder`
for overrides or restarts that need to see the same committed data.

The [xUnit v3 assembly fixture](https://xunit.net/docs/shared-context#assembly-fixture)
starts one PostgreSQL container on the first call. It runs the API's
`DatabaseInitializer` once to migrate and seed a template.
[PostgreSQL cloning](https://www.postgresql.org/docs/current/sql-createdatabase.html)
requires the template to have no open sessions, so initialization disables
connection pooling. Each call creates a separate database. Disposing the root
factory stops its hosts and drops that database. Tests can commit changes
without restoring rows for the next test. Unit tests that never request an
app need no running Docker daemon.

[Feature dependency tests](FanFan.Tests/Architecture/FeatureDependencyTests.cs)
check public constructors and static Wolverine `Handle` parameters for cycles
between features. Users must stay independent of Auth. The check cannot see
services resolved inside method bodies.

The [contract tests](FanFan.Tests/Contracts/OpenApiContractTests.cs)
compare implemented routes and models with the [reference OpenAPI document](../shared/openapi/openapi.json).
Keep the frontend client generated from the full reference while the migration
is in progress.

## Run the API without Docker Compose

Install the same SDK and create a dedicated PostgreSQL database named
`fanfan_dotnet` owned by `fanfan`. The Compose database has no published port.
From `backend-dotnet`, set the password with [User Secrets](https://learn.microsoft.com/en-us/aspnet/core/security/app-secrets?view=aspnetcore-11.0)
and run the API in Development. Replace the sample password with your local one.
User Secrets live outside the checkout and are unencrypted.

```sh
dotnet user-secrets set "Database:Password" "local-only" --project FanFan.Api
DOTNET_ENVIRONMENT=Development dotnet run --project FanFan.Api -- --urls http://127.0.0.1:18080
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
Relative push key paths resolve from the API content root. Use an absolute
`Push__PrivateKeyPath` for a mounted key; the public key is derived from it.

## Configure staging and production

Set `DOTNET_ENVIRONMENT` to `Staging` or `Production` (the host default).
Follow the [deployment checklist](CONFIGURATION.md#staging-and-production-checklist)
for examples, reverse proxies, integrations and the `doctor` preflight check.
Both environments use JSON logs and default to separate migrations.

- Set `Web__PublicUrl` to the public HTTPS address. Keep secure cookies enabled.
- Set `Database__Name`, `Mail__Host`, `Mail__Port` and `Mail__Sender`.
  Override the database host and user when needed.
- Inject `Database__Password`, `Mail__Username`, `Mail__Password`,
  `Web__SecretKey` and `Altcha__HmacKey` through the deployment secret manager.
  Generate each authentication key separately with `openssl rand -hex 32`.
  Replace incompatible keys before deploying. Rotation invalidates outstanding
  email codes and ALTCHA challenges.
- Optionally set `Sentry__Dsn` to enable error reporting with webhook token redaction.

Startup validates the application and database options before migrations.
Keep credentials out of tracked JSON files.

## Authentication and accounts

[Auth](FanFan.Api/Features/Auth/) verifies credentials, runs OAuth flows and
manages sessions. [Users](FanFan.Api/Features/Users/) owns registration,
social account links, profiles, preferences and administration. Both features
map routes on the authorized `/me` group in [Program.cs](FanFan.Api/Program.cs).

Auth calls [UserRegistrationService](FanFan.Api/Features/Users/UserRegistrationService.cs)
for email sign-in and passes verified provider identities to
[SocialAccountService](FanFan.Api/Features/Users/SocialAccountService.cs).
A new social account and its first identity share a transaction. Email
registration retries uniqueness conflicts in separate scopes.

## Read identity in interactors

Inject the scoped `CurrentUserProvider` from `FanFan.Api.Common.Identity`.
Use `RequireId()` or `RequireUser()` for authenticated operations. Both raise
`USER_NOT_AUTHENTICATED` (401) for anonymous callers. Use `Id` or `User` when
anonymous access is allowed. The provider reuses the tracked account loaded
during cookie authentication. SessionService clears the identity on logout
and before each authentication attempt. Keep authorization policies on the endpoints.

## Create an organizer and manage permissions

Apply migrations first. From a Bash terminal in `backend-dotnet`, run the
following against the disposable Compose stack. `users create` reads one
password line from standard input when `--password` is omitted. Choose 10 to
128 characters. Replace `organizer@example.org` with the organizer's own
sign-in address.

```sh
read -rs password
printf '%s\n' "$password" | docker compose exec -T api dotnet FanFan.Api.dll users create Organizer organizer@example.org --role organizer
unset password
docker compose exec -T api dotnet FanFan.Api.dll permissions grant Organizer "*"
docker compose exec -T api dotnet FanFan.Api.dll permissions list Organizer
```

Use `permissions revoke <username> <permission>` to remove a grant. Access
checks read the account's permissions on each request. New accounts receive
random 6-digit user numbers (`100000..999999`), while seeded system accounts
use `0` (`system`) and `1` (`festengine-bot`). When transferring production
accounts in DBeaver, map `users` -> `Users`, `social_identities` ->
`SocialIdentities` and `user_permissions` -> `UserPermissions`.

## Configure login

Use the frontend origin for `Web__PublicUrl`. Allow any additional trusted
origins explicitly in `Web__CorsAllowOrigins`. When running behind Caddy or
another reverse proxy outside loopback, list proxy IPs or CIDRs in
`Web__TrustedProxies__0` so client IP rate limits read `X-Forwarded-For` only
from trusted hops. ASP.NET Core Data Protection keys persist in PostgreSQL
(`DataProtectionKeys`), and sessions, rate limits and cooldowns use PostgreSQL
tables (`AuthSessions`, `RateLimits`, `Cooldowns`).

Development logs codes when SMTP is absent. Only use synthetic addresses in
that mode. Outside Development, set independent random secrets for
`Web__SecretKey` (email codes) and `Altcha__HmacKey` (proof-of-work challenges).
Generate each with `openssl rand -hex 32`. Development allows an empty
`Altcha__HmacKey` to disable challenges. Both code flows wait for SMTP
delivery via MailKit (STARTTLS on port 587 or implicit TLS on port 465) and
return 502 on delivery failure without a background queue. See
[ADR-0061](../docs/adr/0061-dotnet-mailkit.md).

For a host process, set `Web__EnabledOAuthProviders__0=telegram` and
`Web__EnabledOAuthProviders__1=vk` as needed. Supply the corresponding
`Bot__ClientId`, `Bot__ClientSecret`, `Vk__ClientId` and `Vk__ClientSecret`
through secure configuration. Register each callback at
`/api/auth/oauth/{provider}/callback` under the public site URL.
See [ADR-0059](../docs/adr/0059-dotnet-authentication.md).

## Check the frontend

Set `Web__PublicUrl=http://127.0.0.1:15173/` and a non-empty `Altcha__HmacKey`
in the disposable stack's `.env` before starting Compose. From `frontend`,
run this with the Compose stack running.

```sh
PUBLIC_SITE_URL=http://127.0.0.1:15173 \
VITE_API_PROXY_TARGET=http://127.0.0.1:18080 \
pnpm dev --host 127.0.0.1 --port 15173 --strictPort
```

Open the home page in a fresh browser profile. Check that the network response
for `/api/config` has status 200 and includes `deployment.timezone`.
Other features can return 404 during the migration.

For an unmocked browser test, capture the isolated Development API log in
a private temporary file while the test runs. With frontend dependencies and
Playwright Chromium installed, run the following from `backend-dotnet`.
Pass a Chromium executable path as the third argument to use system Chromium.

```sh
node check-login.mjs http://127.0.0.1:15173 /path/to/development.log
```

The script uses the latest logged code. Run it alone. It provisions a synthetic
account, logs in by code, sets a password, signs in from a new browser context
and checks logout. Discard the temporary log after testing.

### Check live schedule updates

Use a fresh disposable stack with an empty programme and the frontend
running as above. The check imports the template, skips and restores an
event and sets the opening as current. A second browser session watches
the visitor page throughout. The test leaves this programme in the database.

From `backend-dotnet` in Bash, create a synthetic organizer and run the check.
Append a Chromium executable path to the Node command for system Chromium.

```sh
password=$(openssl rand -hex 18)
printf '%s\n' "$password" | docker compose exec -T api dotnet FanFan.Api.dll users create StageAdmin stageadmin@example.org --role organizer
docker compose exec -T api dotnet FanFan.Api.dll permissions grant StageAdmin schedule:setup
docker compose exec -T api dotnet FanFan.Api.dll permissions grant StageAdmin schedule:manage
printf '%s\n' "$password" | node check-schedule.mjs http://127.0.0.1:15173
unset password
```
