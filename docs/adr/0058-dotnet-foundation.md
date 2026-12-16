# ADR-0058: Develop the .NET API against an isolated database

- **Status:** Proposed
- **Date:** 2026-12-16
- **Deciders:** FanFan maintainers

## Context

The Python service owns the production schema and the complete frontend contract.
The next festival needs a fresh database. A partial replacement cannot yet serve the whole app.

## Decision

Develop ASP.NET Core 11 alongside Python. Use EF Core and Npgsql with a separate
PostgreSQL database and migration history. Run startup migrations in the single-instance
development stack. Review [deployment options](https://learn.microsoft.com/en-us/ef/core/managing-schemas/migrations/applying)
before production rollout.

Compare implemented operations with the checked-in Python OpenAPI document. Keep
the generated frontend client intact until the replacement covers every operation.

## Consequences

The [local stack](../../backend-dotnet/README.md) can be rebuilt independently.
Maintainers must keep both toolchains current and verify parity until cutover.
Sharing the Alembic database would couple migrations and risk changing live data.
