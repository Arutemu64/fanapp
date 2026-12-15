# Backend Architectural Guidelines

> Testing conventions (unit vs integration, what to fake, rollback isolation)
> live in [testing.md](testing.md).

> `just backend-import-lint` enforces the layer boundaries in `backend/pyproject.toml`. Core imports no outer layer. Application imports concrete collaborators through an explicit allowlist. The check is part of `just backend-check`.

The unauthenticated `GET /config` combines organizer settings with an explicit `PublicDeploymentDTO` from the application-scoped configuration provider. Expose only venue timezone, public notification identifiers, capability flags and the verified public VAPID key. Keep credentials and internal configuration out of the response.

## Rules at a glance

Everything below this section is detail; these rules alone prevent most mistakes.

1. `core/` is pure domain: plain dataclasses, no I/O frameworks. Pydantic is allowed
   only in `core/events/base.py` and `core/vo/fields.py`.
2. `application/` uses concrete SQL gateways, transaction and expiring-state collaborators,
   and deterministic helpers. Keep ORM, SQLAlchemy, vendor adapters, and transports
   behind that boundary. [ADR-0052](adr/0052-selective-ports-and-domain-models.md)
3. Use a concrete `XGateway` for aggregate writes and `read_*` DTO projections.
   CRUD-only records use typed fields or DTOs.
4. Use `typing.Protocol` for retained ports. Each adapter and fake explicitly
   subclasses its port so the type checker catches signature drift.
5. Authorize via `PermissionService.ensure(...)` — never hardcoded role checks.
   Authenticate inside interactors via `CurrentUserProvider.require_user()` — never
   FastAPI `Depends`.
6. Commit only via `uow.commit()`. A fact: `record_event()` inside the aggregate.
   An instruction to do work later: a `Command`, `uow.enqueue()`d in the
   interactor. Both are delivered as PostgreSQL jobs ([ADR-0040](adr/0040-commands-separate-from-domain-events.md)).
7. Translate known `IntegrityError`s to domain exceptions at the gateway with
   `translate_integrity_error` — do not pre-`SELECT` to dodge the race.
8. New domain exception: inherit the semantic marker (`NotFound`, `Conflict`, …)
   listed _first_ in the bases; never edit the status map.
9. Migrations: prefer autogenerate; always review the output (renames emit as
   drop+create; enum member changes need hand-written migrations).
10. Logging: stdlib `logging.getLogger(__name__)`; short static message + scalar ids
    in `extra`; `str(...)` UUIDs; never log secrets, codes, or PII.
11. A create with no natural key whose duplicate does harm takes a client-generated
    UUIDv7 (`UuidVersion(7)` on the input). Replay the same caller and payload
    as success; raise a `Conflict` otherwise, and map `pk_<table>` for the race
    ([ADR-0034](adr/0034-client-generated-ids-for-unkeyed-creates.md)).
12. Wire schema names are the class names, so the suffix says what a model is: an
    application DTO taken as the request body as-is is `…Input`; a route's own
    JSON body, needed because the `…Input` also carries a path param or the
    client IP, is `…Body` (`UpdateScheduleEventBody`); a form or multipart body
    is `…Form`; a read model is `…DTO`, and an interactor's own result wrapper
    `…Output`.
    Every model a client sends (body, form, query) subclasses `InputModel`
    (`application/dto/input.py`), which forbids unknown fields; webhook
    payloads stay lenient. `test_openapi_spec.py` guards it.
    A `PATCH` field is `T | MISSING = MISSING`, never `T | None = None`:
    `null` means "clear", so a field that can't be cleared must refuse it
    ([docs/api.md](api.md) "Field conventions").
    Every response field is required, nullable when it can be empty — no
    defaults on response DTOs (guarded by `test_openapi_spec.py`).
    A person on a record is a `UserRefDTO` in a field named for their role
    (`user`, `awarded_by`, `created_by`, `used_by`), null when nobody is, and
    never a flat `x_user_id` + `x_username` pair; several people are several
    such fields, or a list of refs. A recipient that is always the caller stays
    out of the response (`Field(exclude=True)` when the code still needs it).

## Common task recipes

### Add a persisted aggregate

1. Domain model in `core/models/` (dataclass; subclass `AggregateRoot` if it records events).
2. ORM model in `adapters/db/models/` — storage types only, no VO-typed columns.
3. Add a concrete `XGateway` in `adapters/db/gateways/`. Keep storage conversion in the gateway and expose only domain types, DTOs, or typed scalars. Register event-bearing aggregates with the unit of work on writes and tracked reads.
4. Register the gateway in `GatewaysProvider` (`main/ioc/db.py`). Generate a migration with `just backend-generate-auto <name>` and review it.

### Add a domain event or a command

1. A fact an aggregate records → class in `core/events/<context>.py`, subclassing `DomainEvent`; PascalCase past tense (`ScheduleChangeCreated`); `subject` `<context>[.<entity>].<past-verb>` (`schedule.change.created`). Raise it with `record_event()` inside the aggregate method; the unit of work enqueues it on `uow.commit()`.
2. Enqueue a command with `self.uow.enqueue(...)` before committing.
3. Register the type in `MESSAGE_TYPES` and implement its handler in `presentation/tasks/handlers.py`. Test redelivery and rollback.
4. `subject` is a published contract: renaming one is a migration, not a rename.

### Add a client-facing domain exception / error code

1. Define the exception with the semantic marker first in its bases (`class UserNotFound(NotFound, UserException)`).
2. If it never reaches an HTTP client, list it in `INTERNAL_ONLY` in `tests/unit/presentation/test_exception_status_map.py` — the drift test fails otherwise.
3. Run `just frontend-generate-api`, then add Russian copy for the new code to `ERROR_MESSAGES` in `frontend/src/lib/api/errors.ts` (a compile-time exhaustiveness guard reports it until you do).

### Add an SSE event

1. Add a member to `SSEEventName` (`application/dto/realtime.py`) — snake_case, single token, **no dots**.
2. Run `just frontend-generate-api`, then add the payload type and runtime reader in `frontend/src/lib/services/eventsPayloads.ts`. `pnpm check` requires both entries.

### Change the schedule-import spreadsheet format

The columns an organizer must supply are named in three coupled places — change one, change all three:

1. `REQUIRED_COLUMNS` in `adapters/parsers/schedule.py`, the only authority. Reject a bad file with `InvalidScheduleFile` carrying a `reason` plus the column/row that located it, so the frontend can name the cell instead of saying "bad file".
2. The downloadable template, regenerated with `just backend-generate-schedule-template` (script: `scripts/generate_schedule_template.py`, output: `frontend/static/schedule-template.xlsx`). `tests/unit/adapters/test_schedule_parser.py` parses the committed file, so a forgotten regeneration fails there rather than reaching an organizer.
3. The on-screen column list in `frontend/src/routes/(app)/(protected)/tools/schedule/components/FileFormatGuide.svelte`.

Every column must appear in the header. A row is either an **event** or a
**block start** (ADR-0026), told apart by `type`: blank or `event` for an event,
`block` for a block start whose `title` names the block. A block row must leave
`number`, `duration_seconds` and `nomination_title` blank (`BLOCK_ROW_WITH_EVENT_DATA`
otherwise), and any other `type` is `INVALID_TYPE`. Every event belongs to the
block row above it. On an event row `number` may be left empty: breaks and other
filler rows carry no public number, so `ScheduleEntry.number` is `int | None`
all the way out to the API. `number` is also the only identity an event row has,
so `ImportSchedule` can match a numberless row to nothing — it is imported as a
**new** event, and the numberless events already in the schedule are deleted as
orphans like any other row missing from the file. Block rows are matched by
title.

## Task guides

- [Domain, services and authorization](backend/domain.md) <a name="core-domain--interactors"></a> <a name="services"></a> <a name="authorization"></a> <a name="route-shape"></a>
- [Persistence and transactions](backend/persistence.md) <a name="persistence--transaction-management"></a> <a name="vote-integrity-and-schema-upgrades"></a>
- [Configuration and dependency injection](backend/configuration.md) <a name="config-vs-settings"></a> <a name="dependency-injection-dishka"></a>
- [Domain events, jobs and realtime updates](backend/events.md) <a name="transactional-outbox"></a> <a name="domain-events"></a> <a name="naming-standard"></a> <a name="events-raised-by-aggregates-preferred"></a> <a name="transactional-jobs"></a> <a name="realtime-sse"></a>
- [Notification delivery and formatting](backend/notifications.md) <a name="notification-delivery"></a> <a name="notification-formatting"></a>
- [Moderation, rate limits, schedule, quest and captcha](backend/features.md) <a name="profanity-filtering"></a> <a name="rate-limiting"></a> <a name="schedule-reads"></a> <a name="quest"></a> <a name="captcha"></a>
- [Vendor integrations and webhooks](backend/integrations.md) <a name="anti-corruption-layers-vendor-sync"></a> <a name="festengine-webhook"></a>
- [Presentation, logging and dead code](backend/presentation.md) <a name="presentation-layers"></a> <a name="logging--observability"></a> <a name="dead-code-sweep-vulture"></a>
