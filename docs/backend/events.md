# Domain events, jobs and realtime updates

[Backend guide](../backend.md) · [All tasks](../README.md)

## Domain Events

Two kinds of message share one transport, both subclassing `Message` (`core/events/base.py`) ([ADR-0040](../adr/0040-commands-separate-from-domain-events.md)):

- **Domain event** records a fact about an aggregate, such as `ScheduleChangeCreated`.
- **Command** asks a handler to do work, such as `RunSyncCommand`.

Every concrete type has one registered job handler. A handler can enqueue follow-up commands in its transaction.

### Naming standard

- **Event class** — PascalCase, **past tense**, `<Entity><PastVerb>` (e.g. `ScheduleChangeCreated`, `ScheduleChangeUndone`). An event records something that _already happened_; if you can't name it in the past tense it is probably a command.
- **Command class** — `<Imperative><Subject>Command` (e.g. `CreateNotificationCommand`, `CancelMailingCommand`). The suffix keeps it apart from the interactor that handles it (`CreateNotification`).
- Keep each `subject` stable. It is the persisted task name. Use dot-separated names such as `schedule.change.created` and `cmd.notifications.create`. A rename requires migrating queued jobs.

### Events raised by aggregates (preferred)

When an event directly records a state change on an aggregate, raise it inside the aggregate method using `record_event()`. The interactor does **not** publish these — the `UnitOfWork` handles them automatically. The gateway registers the aggregate when it is added or loaded, and `uow.commit()` writes the recorded events to the **job queue** in the same transaction as the state change (see [Transactional jobs](#transactional-jobs)):

```python
# core/models/schedule_change.py
class ScheduleChange(AggregateRoot):
    @classmethod
    def moved(cls, *, event_id, ...) -> Self:
        instance = cls(...)
        instance.record_event(ScheduleChangeCreated(schedule_change_id=instance.id))
        return instance

    def mark_undone(self) -> None:
        self.record_event(ScheduleChangeUndone(mailing_id=self.mailing_id))

# adapters/db/gateways/schedule_changes.py — register on add/get
async def add(self, change: ScheduleChange) -> None:
    self.session.add(_from_model(change))
    await self.session.flush(...)
    self.uow.register(change)

# application/interactors/schedule_mgmt.py
change = ScheduleChange.moved(event_id=..., ...)
await self.changes_gateway.add(change)
await self.uow.commit()  # writes the change + a ScheduleChangeCreated job atomically
```

`ScheduleChange` follows this pattern; every gateway registers its aggregate in each `add`/`get` method. The `UnitOfWork` pulls events from each registered aggregate exactly once (the internal event list is cleared on store) and writes them as jobs in the same transaction, so a rolled-back transaction never emits events. When you add a new aggregate that records events, register it in its gateway's `add`/`get` methods — that is the only wiring required.

### Transactional jobs

`UnitOfWork.commit()` collects aggregate events and explicit commands and defers
them through `adapters/db/jobs.py` on the current SQLAlchemy session's psycopg
connection. The transaction commits business rows and jobs together. Never
defer through a separate connection for a change that must be atomic.

The separate `worker` process runs Procrastinate with four concurrent jobs.
Schedule-change creation jobs share an ordered execution lock. Each handler
commits its subscription reminder markers before the next change reads them.
Delivery jobs still run in parallel across channels and batches.

Handlers validate the payload, open a fresh Dishka scope and retry errors up
to four times with exponential delays. Use stable IDs and idempotent handlers
because execution can repeat. Recovery checks stale worker heartbeats and
overdue deliveries every minute. See [ADR-0053](../adr/0053-transactional-postgres-jobs.md).

## Realtime (SSE)

One dedicated PostgreSQL listener per API process receives `fanfan_live` signals.
`adapters/db/realtime.py` accepts only typed invalidations and notification batch IDs. The server reads private content and recipient
IDs from PostgreSQL. Never put a body, credentials or user ID in a signal.
A missed update is recoverable from the regular API.

An SSE message to every open screen is a **live update**, never a "broadcast": that word is the organizer's hand-written mailing ([GLOSSARY.md](../../GLOSSARY.md)).

**Every SSE event name is a member of the `SSEEventName` `StrEnum`** (`application/dto/realtime.py`). `SSEMessage.event_name` uses this enum. Follow [Add an SSE event](../backend.md#add-an-sse-event) to update the server and client together.

Naming standard for new events:

- Use snake_case names.
- Prefer `<entity>_<event>` for new names.
- The OpenAPI spec exposes the enum as the `GET /events` item's `event` type. `pnpm check` requires the frontend payload types and readers to match the generated `SseEventName` union. The readers drop malformed payloads before they reach listeners.

**Subscription readiness**. The handshake follows a successful LISTEN and local
registration. A listener disconnect or a full 64-message client queue ends the
affected streams so the existing reconnect flow refreshes cached data.

**Liveness heartbeat**: the `/events` route injects a named `ping` event after `HEARTBEAT_INTERVAL_SECONDS` (15s) of stream silence — `ping` is the one `SSEEventName` never published via `RealtimeGateway`. Comment-based keepalives are invisible to the browser `EventSource` API, so the frontend watchdog (`HEARTBEAT_TIMEOUT_MS`, 3x the interval = 45s, in `events.svelte.ts`) relies on these pings to detect silently dead connections (Wi-Fi roaming, NAT timeouts) and reconnect. 15s sits inside the 30s floor of cellular NAT gateway idle timeouts. If you change the interval, keep it below common proxy idle timeouts (60s) and update the frontend timeout to match.

**Shutdown**: streams never end on their own, so uvicorn's graceful shutdown is bounded (`UVICORN_TIMEOUT_GRACEFUL_SHUTDOWN`, 5s). When it expires, uvicorn cancels the open streams and runs the lifespan shutdown. See [deployment.md](../deployment/proxy.md#stopping-the-api-with-sse-streams-open).
