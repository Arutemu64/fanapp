# ADR-0070 — Separate database ownership from cluster administration

- **Status** Accepted
- **Date** 2026-12-28

## Context

The [official PostgreSQL image](https://hub.docker.com/_/postgres) grants
`POSTGRES_USER` cluster superuser privileges. [Startup migrations](0064-aspnet-deployment.md)
and Wolverine need schema creation in one database. A [superuser](https://www.postgresql.org/docs/current/role-attributes.html)
can bypass permission checks across the cluster.

## Decision

Use a dedicated database owner for the application and its logical backups.
Initialize the cluster with a temporary password and disable password login
for `postgres` before TCP startup. Run recovery commands through the local socket
inside the database container. Require the application role to authenticate
without superuser privileges before starting the API.

## Consequences

The application can still change its own schema. Running a separate migration
process would let us restrict that privilege further. Existing superuser-based
installations need a [planned restore](../deployment/backups.md#move-an-older-installation-to-a-restricted-database-owner).
Protect access to the Docker daemon and database container as administrative access.
