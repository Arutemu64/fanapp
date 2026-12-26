# Backend tests

Run `just backend-install`, `just backend-check`, `just backend-test` and
`just backend-check-migrations`. The [test project](../../backend/FanFan.Tests/)
uses xUnit and Microsoft.Testing.Platform. Start Docker for Testcontainers.
The PostgreSQL fixture creates a migrated template for isolated tests.

Exercise successful and denied requests in the owning feature suite. Check
[contract compatibility](../../backend/FanFan.Tests/Contracts/) for wire changes.
See [build and test](../../backend/README.md#build-and-test) for individual commands,
Wolverine generation and fixture details.

## Backend coverage

Run `just backend-coverage` with Docker running. Open the Cobertura XML under
`backend/TestResults/` in a coverage viewer. The regular `just backend-test`
run skips instrumentation.

The backend CI job reports line and branch coverage for `FanFan.Api` in the
job summary and keeps the `backend-coverage` artifact for seven days. Use the
report to find untested behavior. No coverage percentage blocks a merge.
See [ADR-0067](../adr/0067-backend-coverage.md).
