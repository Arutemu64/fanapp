# ADR-0060: Run Wolverine jobs in the .NET API

- **Status:** Accepted
- **Date:** 2026-12-18
- **Deciders:** FanFan maintainers

## Context

A settings change and the work it triggers must commit together. The API also
needs delayed retries, recurring maintenance and recovery after process loss.
The API already stores application data in PostgreSQL.

## Decision

Use Wolverine 7 with its [EF Core outbox](https://wolverinefx.net/guide/durability/efcore/outbox-and-inbox.html),
PostgreSQL durability and [recurring messages](https://wolverinefx.net/guide/messaging/recurring).
Run the workers in the API. Keep PostgreSQL notifications for live invalidation.
This replaces the worker in [ADR-0053](0053-transactional-postgres-jobs.md).

## Consequences

Wolverine owns the jobs schema and needs permission to initialize it.
Release builds use pre-generated static handlers (`codegen write`) instead of
Wolverine's runtime compiler. `WolverineFx.EntityFrameworkCore` still brings
Roslyn workspace assemblies as transitive dependencies. Monitor dead letters.
Handlers must tolerate redelivery. A sequential queue serializes local execution,
but a retry can arrive after newer work. Invalidate the current state and read
it again. The [schedule editor](../backend/schedule.md#commit-a-change) serializes writes in PostgreSQL.

## Alternatives considered

[Hangfire](https://docs.hangfire.io/en/latest/background-methods/performing-recurrent-tasks.html)
supports recurring jobs and includes an operations dashboard. Choosing it alone
would require a PostgreSQL storage provider and a verified way to enlist jobs
in the existing EF transaction. Running both adds another scheduler, storage
schema and retry policy. Revisit this if operators require dashboard workflows
that Wolverine cannot provide.
