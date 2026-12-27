# ASP.NET Core backend

Start with the [request walkthrough](../backend/README.md#follow-a-request-through-the-code)
and [coding conventions](../backend/AGENTS.md). See [ADR-0069](adr/0069-backend-features.md)
for the choice of feature folders and concrete services.

## Add a feature

1. Put the endpoint, DTOs and service together under [Features](../backend/FanFan.Api/Features/).
   Register services and map routes in [Program.cs](../backend/FanFan.Api/Program.cs).
2. Check [authorization and identity](backend/accounts.md), [persistence](backend/persistence.md)
   and [configuration](../backend/CONFIGURATION.md).
3. Update the [API contract](api.md#api-contract-and-generation) and run
   [backend tests](testing/backend.md).

## Feature guides

- [Schedule imports, edits and recall](backend/schedule.md)
- [Tickets, vendor sync and FestEngine](backend/integrations.md)
- [Jobs, notifications and live events](backend/jobs.md)
- [Accounts and permissions](backend/accounts.md)

## Invalidate public caches after a write

Each API process keeps two [HybridCache](adr/0065-public-read-caches.md) entries
in memory. Only cache data that every visitor can see.

| Route           | Cached value             | Lifetime   | Invalidation signal |
| --------------- | ------------------------ | ---------- | ------------------- |
| `GET /schedule` | Serialized JSON and ETag | 30 seconds | `schedule_updated`  |
| `GET /config`   | Public configuration     | 60 seconds | `config_updated`    |

1. Stage the matching Wolverine message in the transaction that changes the
   public response. Use `ScheduleUpdated` for programme edits and `ConfigUpdated`
   for public settings, including schedule changeover time. Private settings
   changes alone leave both caches intact.
2. After commit, invalidate the local cache before flushing the outbox.
   Follow [ScheduleEditor](../backend/FanFan.Api/Features/Schedule/ScheduleEditor.cs)
   or [SettingsService](../backend/FanFan.Api/Features/Settings/SettingsService.cs).
   This lets the writer read its change immediately.
3. On every replica, [LiveEvents](../backend/FanFan.Api/Features/Realtime/LiveEvents.cs)
   must invalidate the matching entry before sending the SSE signal. Clients
   can refetch as soon as they receive it. Invalidate both entries when the
   PostgreSQL listener disconnects and again after it starts listening, since
   reads during the gap can cache stale data.

Invalidation switches to a fresh key. A read already in progress can finish
under the old key, which expires on its own. Keep a separate database scope
for each shared fill because it can outlive the first request.

To verify a new write path, warm both replicas, write through one and read it
back immediately. After the other replica emits the signal, check its response
and, for the schedule, confirm the old ETag no longer returns 304.
