# Backend tests

Run `just backend-install`, `just backend-check`, `just backend-test` and
`just backend-check-migrations`. The [test project](../../backend/FanFan.Tests/)
uses xUnit and Microsoft.Testing.Platform. Start Docker for Testcontainers.
The PostgreSQL fixture creates a migrated template for isolated tests.

Exercise successful and denied requests in the owning feature suite. Check
[contract compatibility](../../backend/FanFan.Tests/Contracts/) for wire changes.
See [build and test](../../backend/README.md#build-and-test) for individual commands,
Wolverine generation and fixture details.
