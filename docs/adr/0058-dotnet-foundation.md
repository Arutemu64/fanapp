# ADR-0058: Develop the .NET API against an isolated database

- **Status:** Superseded by [ADR-0064](0064-aspnet-deployment.md)
- **Date:** 2026-12-16
- **Deciders:** FanFan maintainers

## Context

An isolated database let maintainers develop and compare the replacement API
without changing the live schema. That temporary stack was retired when the
API became the sole backend. Use the [local quickstart](../../README.md#getting-started).
