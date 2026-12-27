# Backend tests

## Build and test

Start Docker for PostgreSQL integration tests. Run from the repository root
with the [pinned SDK](../../backend/global.json).

```sh
just backend-install
just backend-check
just backend-test
just backend-check-migrations
```

[Recipes](../../justfile) run the .NET commands from `backend/` so the SDK
selects Microsoft.Testing.Platform. For individual checks use
`just --show backend-check`. Run `just backend-format` for formatting.
CI also runs `editorconfig-checker` from `backend/`.

## Regenerate Wolverine handlers

Release builds load pre-generated handlers. After adding, changing or removing
handlers, run these commands from `backend/`. Clear only the generated directory
so stale wrappers cannot break compilation.

```sh
rm -rf FanFan.Api/Internal/Generated
DOTNET_ENVIRONMENT=Development Database__Password=codegen-only dotnet run --project FanFan.Api --no-launch-profile -- codegen write
```

Review new, changed and removed files under `FanFan.Api/Internal/Generated/`.
Commit the generated files with the handler change. Rerun the build and tests.

## Write a test

Exercise successful and denied requests in the owning feature suite.

[FanFan.Tests](../../backend/FanFan.Tests/) covers configuration, HTTP behavior and API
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

[Feature dependency tests](../../backend/FanFan.Tests/Architecture/FeatureDependencyTests.cs)
check public constructors and static Wolverine `Handle` parameters for cycles
between features. Users must stay independent of Auth. The check cannot see
services resolved inside method bodies.

The [contract tests](../../backend/FanFan.Tests/Contracts/OpenApiContractTests.cs)
compare implemented routes and models with the [OpenAPI snapshot](../../shared/openapi/openapi.json).
Follow the [generation instructions](../api.md#api-contract-and-generation)
after changing the contract.

## Backend coverage

Run `just backend-coverage` with Docker running. Open the Cobertura XML under
`backend/TestResults/` in a coverage viewer. The regular `just backend-test`
run skips instrumentation.

The backend CI job reports line and branch coverage for `FanFan.Api` in the
job summary and keeps the `backend-coverage` artifact for seven days. Use the
report to find untested behavior. No coverage percentage blocks a merge.
See [ADR-0067](../adr/0067-backend-coverage.md).
