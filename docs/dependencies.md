# Dependency pinning and Renovate

## Shared pins

[global.json](../global.json) links to the backend SDK and test runner selection.
Keep the SDK image in [Dockerfile](../backend/Dockerfile) aligned. Manage NuGet
versions in [Directory.Packages.props](../backend/Directory.Packages.props)
and local tools in [the tool manifest](../backend/.config/dotnet-tools.json).
Run `just backend-install` after changes.

[mise.toml](../mise.toml) pins Node, pnpm and repository tools. Keep the
frontend manifest and lockfile together. Match the Playwright CI container
to the installed runner. Match the PostgreSQL tag and digest in Compose and
[PostgresFixture](../backend/FanFan.Tests/Infrastructure/PostgresFixture.cs).
The backup image must follow the database major version.

## Check and update pins

Run `just check-toolchain`, `just test-dependencies` and `just renovate-check`.
Extend [the checker](../scripts/check_toolchain.py) and [Renovate](../.github/renovate.jsonc)
when a version acquires another owner. Repository checks use Python 3.11+ with
the standard library. The application images do not require Python.

## Versioning the app

Set the release version in [FanFan.Api.csproj](../backend/FanFan.Api/FanFan.Api.csproj)
and the [shared OpenAPI contract](../shared/openapi/openapi.json) together.
The local production build reads the project version. CI checks both values
and uses the contract version for the frontend. The Git SHA identifies
a build. Deploy both [published images](deployment/images.md) with the same
verified run tag so a rebuild cannot mix releases.
