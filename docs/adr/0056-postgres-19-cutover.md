# ADR-0056: Restore PostgreSQL 18 into a fresh Compose project

- **Status:** Superseded by [ADR-0064](0064-aspnet-deployment.md)
- **Date:** 2026-12-13
- **Deciders:** Project maintainers

## Context

The proposed upgrade would restore a PostgreSQL 18 dump into a second
Compose project and retain the original volume for rollback. The festival
deployment instead starts with an empty database. Use the
[deployment guide](../deployment.md) for a new installation.
