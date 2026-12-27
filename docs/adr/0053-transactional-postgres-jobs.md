# ADR-0053: Transactional PostgreSQL jobs and live updates

- **Status:** Accepted. Keep transactional jobs, inbox publication and live signals. [ADR-0060](0060-dotnet-jobs.md) replaces the worker and queue implementation.
- **Date:** 2026-12-12

## Context

The API, background jobs and user inbox share one PostgreSQL database. The previous
outbox protected the first commit, but a separate relay, broker acknowledgements
and channel consumers added more failure points. Replaying a whole broadcast or
retrying every device after a partial push failure could send duplicates.

## Decision

Use [Procrastinate](https://procrastinate.readthedocs.io/) in a separate worker
running the API image. Pass the current SQLAlchemy transaction's psycopg connection
when deferring jobs. This replaces the relay, NATS, FastStream and broker schedules
from ADRs 0004, 0015 and 0046. Keep the distinction between events and commands in
ADR-0040 and the user-visible status rows from ADR-0010.

For this event's audience, commit each mailing once. Keep the SQL chunks from
ADR-0041, with one job per channel per chunk. Store recipient and device outcomes
separately. A finished mailing means the inbox is populated, as in ADR-0042.
The worker checks consent, expiry and cancellation again before external delivery.

Use Procrastinate periodic jobs for recovery, retention and optional vendor syncs.
Keep SSE ephemeral. PostgreSQL [NOTIFY](https://www.postgresql.org/docs/current/sql-notify.html)
carries only invalidations or a batch UUID. The API reads committed content and
routes it by the stored owner. Reconnects refresh the client's view.

## Consequences

The database owns both the backlog and application data. Monitor queue age,
WAL, vacuum, disk and request latency together. Large audiences still require
linear writes. Benchmark on production-sized hardware before increasing the
audience or worker count. Consider partitioning work across separate queues
if long broadcasts delay schedule alerts. Revisit a broker for independent
services that need their own subscriptions or replay.

A provider can accept a send just before the worker dies. A later attempt can
duplicate it unless the provider honors an idempotency key. A backup restore
can also replay pending sends. Operators must inspect pending work before
restarting a restored worker.

This change targets a fresh installation. The migration drops the previous
outbox without draining it. Downgrading removes queued jobs and delivery history.
