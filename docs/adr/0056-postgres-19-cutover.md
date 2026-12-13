# ADR-0056: Restore PostgreSQL 18 into a fresh Compose project

- **Status:** Proposed
- **Date:** 2026-12-13
- **Deciders:** Project maintainers

## Context

PostgreSQL 19 cannot use 18's data directory directly. Fanapp hosts one
database on a small VPS and already takes custom-format logical backups.
[pg_upgrade](https://www.postgresql.org/docs/19/upgrading.html) can reduce
downtime but requires both sets of server binaries. Logical replication
would require running two clusters and coordinating the final switchover.

## Decision

Stop writes and restore a final verified dump into PostgreSQL 19 under a new,
persistent Compose project name. Compose scopes the database volume by project,
so the original volume stays available for rollback. Keep the existing service
definitions and follow the [cutover guide](../deployment.md#upgrading-from-postgresql-18-to-19).

## Consequences

Budget downtime for the dump, restore and validation, and disk space for both
clusters and the dump. Keep the new project name stable across deployments.
Before writes resume, operators can restart the old project on its original
volume. After the first writes on 19, rollback requires reconciling data and
worker activity to avoid lost updates or duplicate sends.
