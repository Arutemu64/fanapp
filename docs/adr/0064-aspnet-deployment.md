# ADR-0064: Deploy ASP.NET Core as the FAN FAN backend

- **Status:** Accepted
- **Date:** 2026-12-20
- **Deciders:** Project maintainer

## Context

The ASP.NET implementation covers the shared API contract. No installation runs
between festivals. Each festival starts with an empty database.

## Decision

Use the root Compose stack and existing database volume name. Ship a single API
image with EF Core startup migrations and Wolverine jobs. Retire the separate
Python application, migration and worker services and the isolated .NET stack.

## Consequences

The API needs schema creation privileges. Keep one API instance during startup.
Use [fresh deployment](../deployment.md) and verify backups against EF tables.
The old database schema cannot be used directly. The shared OpenAPI document
remains the frontend contract.
