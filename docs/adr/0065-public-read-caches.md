# ADR-0065: Cache public reads in each API process

- **Status:** Proposed
- **Date:** 2026-12-21
- **Deciders:** FanFan maintainers

## Context

An SSE update can prompt every visitor to fetch the same schedule at once.
Even a conditional request used to read the programme, serialize it and hash
the result. Public configuration also gets simultaneous reads on reconnect.

## Decision

Use [Microsoft.Extensions.Caching.Hybrid](https://learn.microsoft.com/en-us/aspnet/core/performance/caching/hybrid?view=aspnetcore-11.0)
with local memory for the schedule and public configuration. HybridCache
shares a single fill among concurrent readers of the same key in one process.
Use the [existing PostgreSQL signals](0060-dotnet-jobs.md) to invalidate each
replica's copy.

## Consequences

Each replica can rebuild once per cold key. In a local test with 1,000 clients,
200 events and three changes, full schedule reads fell from 3,010 to 12.
Replicas can briefly disagree while a signal is in transit. Writers and
listeners must follow the [invalidation rules](../backend.md#invalidate-public-caches-after-a-write).
Short lifetimes limit stale reads if a signal is missed.

## Alternatives considered

- Plain `IMemoryCache` would require our own coordination for simultaneous misses.
- Redis would add a network dependency to share two small entries. Each process
  would still need to invalidate its local copies.
