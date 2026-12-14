# Testing Guidelines

How the test suites are structured and the conventions to follow when adding
tests. The backend suite lives under `backend/tests/` and runs with `pytest` +
`uv`; the frontend suite is colocated under `frontend/src/` and runs with
Vitest ([Frontend](#frontend) below).

> **Whether a change needs a new test is your call — make it deliberately,
> rather than defaulting either way.** Write one when the change encodes a rule
> that can break silently: a permission, a state transition, an ordering or
> time calculation, a parser, or a bug you just fixed. Skip it for copy,
> styling, config, and refactors an existing test already covers. On a close
> call, write the test.
>
> The **existing** suite is not optional: CI runs `pytest tests` and
> `pnpm test`, so a change that breaks a test is broken. And `just backend-check` (or `just frontend-check`) still run after every change.

Everything from here to [Frontend](#frontend) describes the **backend** suite.

## Rules at a glance

Everything below this section is detail; these rules alone are enough to add a
correct test.

1. **Pure domain logic** (`core/`) → `@pytest.mark.unit` test in `tests/unit/`.
   Instantiate the object, call the method, assert. No mocks, no database, no
   DI container.
2. **An interactor** (`application/interactors/`) → `@pytest.mark.integration`
   test in `tests/integration/<feature>/`. Runs against real PostgreSQL.
   Resolve the interactor from `dishka_request`, assert on persisted
   state and enqueued/published events and commands. **Never unit-test an interactor with
   mocked gateways** — its behavior lives in SQL.
3. **Copy the reference example**:
   `tests/integration/schedule_mgmt/test_set_current_event.py` (happy path,
   permission failure, rate limit, rollback on error).
4. **Real vs fake**: everything behind PostgreSQL is real (gateways,
   `UnitOfWork`, rate limiter, sessions), and so are deterministic helpers
   (hasher, Jinja, sanitizer, profanity filter). Ports that reach _other_ external systems (SMTP,
   Telegram, WebPush, realtime) are faked. New side-effecting port? Add a
   recording fake in `tests/fakes/` and register it in
   `tests/integration/conftest.py` via `AnyOf[ThePort, TheFake]`.
5. **Fixtures are for plumbing only** (`login`, `jobs`, `uow`, user
   personas like `visitor` / `schedule_editor`). The interactor
   under test and the gateways you assert on are resolved explicitly with
   `dishka_request.get(...)` in the test body — never hidden in a fixture.
6. **No cleanup code.** Database writes roll back automatically after every
   test. Don't truncate tables or hand-pick unique ids.
7. **HTTP tests cover critical paths only** (`tests/integration/http/`):
   one test per user journey the convention can't run without. See
   [HTTP tests](#http-tests--for-critical-paths).

## Two layers

| Layer       | Location             | Marker                     | Infrastructure                   | Speed   |
| ----------- | -------------------- | -------------------------- | -------------------------------- | ------- |
| Unit        | `tests/unit/`        | `@pytest.mark.unit`        | none                             | instant |
| Integration | `tests/integration/` | `@pytest.mark.integration` | real PostgreSQL (testcontainers) | seconds |

HTTP tests (`tests/integration/http/`) sit inside the integration tier and
carry its marker.

Every test is marked by the directory it lives in: a `pytest_collection_modifyitems`
hook in `tests/conftest.py` adds `unit` under `tests/unit/` and `integration`
under `tests/integration/`, so `-m unit` + `-m integration` always add up to the
whole suite. A test outside both directories, or carrying the other tier's
marker, fails collection. The per-file `pytestmark` lines are therefore
optional; keeping them is harmless. `just backend-test` runs the unit tier.

Run a subset by marker:

```sh
cd backend
uv run pytest -m unit           # fast, no Docker required
uv run pytest -m integration    # requires a running Docker daemon
uv run pytest                    # everything
uv run pytest --cov             # with coverage (config in pyproject.toml)
```

`filterwarnings = ["error"]` is set in `pyproject.toml`: any warning fails the
run, so fix the call site. Ignore a third-party warning only with a narrow
`ignore::` entry there, commented with why it cannot be fixed here.

Integration tests need Docker available (testcontainers spins up a real
PostgreSQL). The Compose configuration tests also need Docker Compose v2 with
`!override` support. They render both overlays with disposable credentials and
check service isolation without starting the stack. Bootstrap and doctor unit
tests use temporary directories and leave the checkout's secrets untouched.

### Coverage

`just backend-test-cov` runs the whole suite under coverage with a
term-missing report; config lives in `[tool.coverage.*]` in
`backend/pyproject.toml`. **Measure over the full run, not `-m unit`:**
interactor behavior lives in the integration tests (see rule 2 above), so a
unit-only number reports the entire `application/` layer as uncovered and is
misleading.

CI renders coverage into each backend run's **job summary** (Actions → the
run → _Summary_) — a headline total plus a collapsible per-file table. It's
reporting only: there is no third-party upload, no token, and **no
`--cov-fail-under` gate**, so a dip in coverage never fails a PR on its own.

## Unit tests — for `core/`

Pure domain logic (`core/models/`, `core/vo/`, `core/services/`, `core/utils/`)
is tested in isolation: instantiate the object, call the method, assert. No DI
container, no database, no async fixtures. These protect domain rules
(aggregate state machines, value-object validation, event recording) cheaply.

```python
pytestmark = pytest.mark.unit

def test_set_as_used_twice_raises():
    ticket = _ticket(used_by=UserId(uuid7()))
    with pytest.raises(TicketAlreadyUsed):
        ticket.set_as_used(UserId(uuid7()))
```

Aggregates record domain events via `record_event`; assert on `pull_events()`
to verify the right event was raised. Pure application projections can also be
tested directly, as in `tests/unit/application/test_get_public_config.py`.

### Drift guards

A handful of unit tests exist for a different reason: the repo commits
generated artifacts, and a stale one fails silently — it stays internally
consistent, so every other gate goes green while it describes code that no
longer exists. Each committed artifact therefore gets a test that regenerates
it in memory and compares:

| Test                                                                           | Guards                                                                     | Fix a failure with                        |
| ------------------------------------------------------------------------------ | -------------------------------------------------------------------------- | ----------------------------------------- |
| `unit/presentation/test_openapi_spec.py`                                       | `shared/openapi/openapi.json` vs. the routers and DTOs                     | `just frontend-generate-api`              |
| `unit/adapters/test_schedule_parser.py::test_parses_the_downloadable_template` | `frontend/static/schedule-template.xlsx` vs. the parser's required columns | `just backend-generate-schedule-template` |
| `integration/test_migrations.py::test_no_migration_drift`                      | the ORM models vs. the migrations (needs Docker)                           | `just backend-generate <name>`            |

The second half of the API contract chain — the generated hey-api client
(`frontend/src/lib/api/generated/`) vs. the spec — is checked by
`just frontend-check-api` (regenerate + `git diff`) rather than a test, because
it belongs to the frontend toolchain. See [api.md](api.md).

Adding a generated file that gets committed? Add its guard in the same change,
and state the regeneration command in the failure message — the person who
trips it is rarely the person who wrote it.

**A guard must depend only on committed files.** Any field the artifact takes
from the environment — a version read from installed package metadata, a build
SHA, a timestamp, a hostname — makes the comparison answer differently on a
laptop than in CI, and a guard that cries wolf gets ignored or deleted. Keep
such values out of the artifact where you can. Where you cannot, exclude the
field from the comparison and give it its own assertion against its own
committed source of truth: `test_openapi_spec.py` compares every byte of the
spec except `info.version`, then checks that field against `pyproject.toml`.

## Integration tests — for interactors

Interactors are tested **through the real stack**: a real database and real
gateways, resolved from the Dishka container, exactly as in
production. We do not unit-test interactors with mocked gateways — most of
their behavior lives in SQL (constraints, cascades, joins, locking), so a
mock-only test would assert call order and re-encode the implementation
instead of verifying behavior.

A test resolves what it needs from `dishka_request`, sets up state through
gateways, runs the interactor, and asserts on persisted state and
enqueued events and commands. The shared plumbing (acting user, jobs, unit of
work) comes in as fixtures; the interactor under test and the
gateways it asserts on stay explicit so a reader sees the test's
surface at a glance:

```python
pytestmark = [pytest.mark.asyncio, pytest.mark.integration]

async def test_set_current_event_replaces_previous_current_and_records_change(
    dishka_request: AsyncContainer,
    schedule_editor: User,
    login: Callable[[User], None],
    jobs: QueuedJobs,
    uow: UnitOfWork,
):
    login(schedule_editor)                  # set the acting user
    interactor = await dishka_request.get(SetCurrentScheduleEvent)
    ...
    assert [
        (m.subject, m.payload) for m in await jobs.pending(1000)
    ] == as_jobs(ScheduleChangeCreated(...))
```

`tests/integration/schedule_mgmt/test_set_current_event.py` is the reference
example to copy from — happy paths, the permission failure, the rate-limit
path, and an error path that rolls back.

### Shared plumbing fixtures

These live in `tests/integration/conftest.py` and exist only to remove the
identical `dishka_request.get(...)` boilerplate every test would otherwise
repeat:

| Fixture | Type                     | Use                                                                                           |
| ------- | ------------------------ | --------------------------------------------------------------------------------------------- |
| `login` | `Callable[[User], None]` | `login(user)` sets the acting user (wraps `FakeIdProvider`)                                   |
| `jobs`  | `QueuedJobs`             | assert on enqueued aggregate events: compare `pending(...)` against the `as_jobs(...)` helper |
| `uow`   | `UnitOfWork`             | commit setup state; `uow.rollback()` after an expected error                                  |

Rule of thumb: take the plumbing you need from fixtures, but resolve the
**interactor under test and its gateways explicitly** in the body
— do not hide what a test exercises behind more fixtures.

## What is real and what is faked

The rule follows the architecture: **run everything behind the DB
adapters for real; fake the ports that reach other external systems.**

| Dependency                                                               | In tests                       | Why                                                                                                                                               |
| ------------------------------------------------------------------------ | ------------------------------ | ------------------------------------------------------------------------------------------------------------------------------------------------- |
| Gateways, `UnitOfWork`                                                   | **real** (PostgreSQL)          | behavior is in the SQL                                                                                                                            |
| `TokenRegistry`, `SessionStore`, `RateLimiter`, `Cooldown`               | **real** (PostgreSQL)          | behavior is in the upserts and expiry checks                                                                                                      |
| `PasswordHasher`, Jinja `TemplateRenderer`                               | **real**                       | deterministic, no external I/O                                                                                                                    |
| `QueuedJobs`                                                             | **real database**              | Inspect jobs in the current transaction. The worker tests in `tests/integration/http/test_background.py` use a migrated clone and committed rows. |
| `IdProvider`                                                             | **fake** (`FakeIdProvider`)    | the test sets the acting user                                                                                                                     |
| `EmailSender`, notifier ports, `VkMessagesPermission`, `RealtimeGateway` | **fake**                       | external side-effects (SMTP / Telegram / WebPush / live updates)                                                                                  |
| `TicketsSource` (TicketsCloud)                                           | **fake** (`FakeTicketsSource`) | external HTTP; test supplies the tickets a sync should see and the refunded sales it should revoke                                                |
| `CosplaySource` (Cosplay2)                                               | **fake** (`FakeCosplaySource`) | external HTTP; test supplies nominations/participants, or sets `raises` to exercise the failure path                                              |

Fakes live in `tests/fakes/` and record what they received so tests can assert
on it. When you make a new side-effecting port testable, add a fake there and
register it in the test container (`tests/integration/conftest.py`) via
`AnyOf[ThePort, TheFake]` so a test can resolve either the port or the fake.

### Test doubles subclass what they stand in for

A fake or stub **names its port in the base list**, exactly as a production
adapter does ([ADR-0005](adr/0005-ports-as-protocol-with-explicit-adapter-subclassing.md)):
`class FakeCosplaySource(CosplaySource):`, not a bare `class FakeCosplaySource:`
silenced at the call site. `ty` checks `tests/` too, so the inheritance is what
makes a port signature change fail the type check instead of the test run — and
a partial double is fine, since only the methods it does define are checked.

Integration tests use concrete gateways, expiring-state collaborators, and
the unit of work. For a test double of an external client such as
`WebPushClient` or `TCloudClient`, subclass the client and skips `super().__init__()`, since the overrides replace every use
of what the real constructor builds. Where even that is impossible, the double
stays structural and the call site carries a `# ty: ignore[<rule>]` naming the
reason. Mypy-syntax `# type: ignore[code]` does **not** work: ty ignores a
bracketed code without a `ty:` prefix, so such a comment suppresses nothing
([ty suppression](https://docs.astral.sh/ty/suppression/)).

## Test isolation: rollback per test

Each integration test runs inside its own database transaction that is **always
rolled back** when the test ends — nothing is persisted and no test sees another
test's writes, even though interactors call `uow.commit()` normally.

This is implemented by `TestSessionProvider`
(`tests/fixtures/db_session.py`), which binds the session to a per-test
connection with `join_transaction_mode="create_savepoint"`: an interactor's
`commit()` only releases a SAVEPOINT, while the outer transaction is rolled
back at teardown. It is registered after `DbProvider` so it overrides the
production session (Dishka resolves the last provider registered for a type).

Consequences:

- You do **not** need to clean up database rows, and you do not need to
  hand-pick unique ids to avoid collisions between tests.
- The expiring-state adapters (`adapters/db/expiring/`) run on the same
  per-test connection: `TestSessionProvider` also overrides
  `ExpiringSessionFactory`, binding it to that connection, so their writes see the
  test's rows and roll back with them.
- Schema and seed data (the `system` user, permissions) are created once per
  session by Alembic migrations and are visible to every test.

## Container wiring (`tests/integration/conftest.py`)

The session-scoped `dishka` fixture builds a container from the real IoC
providers plus test overrides. `make_test_providers()` holds the list it
shares with the HTTP container, which swaps `TestDbProvider` and
`TestSessionProvider` for a cloned database and adds `FastapiProvider` and
`WebAuthProvider`:

- Real providers include `InteractorsProvider`, `DbProvider`, `GatewaysProvider`,
  `ExpiringStateProvider`, `ServicesProvider`, and `InProcessProvider`.
- Test: `TestDbProvider` (testcontainers config), `TestConfigProvider`
  (fixed test `WebConfig` for the session store and token registry — the full
  `EnvConfig` is not built in tests), `TestSessionProvider` (rollback session),
  and the fakes above.
- `skip_validation=True` is intentional: external integrations (Telegram Bot API, SMTP, OAuth) are not wired, so interactors needing them are not
  yet resolvable. Everything else resolves. Both vendor syncs sit behind
  ports with fakes (`FakeTicketsSource`, `FakeCosplaySource`), so the sync
  interactors are testable. When the remaining integrations gain a port + fake,
  register them and the flag can eventually be dropped.
- `TestSyncProvider` overrides `AvailableSyncSources`, whose real factory in
  `SyncProvider` reads the `EnvConfig` tests never build. Like
  `TestSessionProvider`, it must be registered **after** the provider it
  overrides — Dishka resolves the last provider registered for a type.

## HTTP tests — for critical paths

`tests/integration/http/` drives the assembled app (`build_app` in
`presentation/web/factory.py`) through `httpx2.AsyncClient` +
`ASGITransport`, the documented way to test FastAPI from async code
([FastAPI](https://fastapi.tiangolo.com/advanced/async-tests/)). Every
middleware, the exception handlers, the session cookie and the production
Dishka graph run; only the external ports are faked, as in the table above.

They exist for what the lower tiers can't see: the wiring between layers. An
interactor test proves the rule; a router unit test proves the request
shape; neither proves that a cookie set by one request authenticates the
next. Keep the tier thin, because every test up here is slow to run and
costly to keep ([Fowler](https://martinfowler.com/articles/practical-test-pyramid.html)).

Rules:

1. **Critical paths only.** A path qualifies when the convention breaks
   without it: sign in and stay signed in, see the schedule change, vote.
   Write one test per journey, plus one per cross-cutting contract (401 and
   403 as problem+json, security headers). Everything else goes lower.
2. **Never repeat an interactor's cases.** Edge cases, permissions per role
   and rate limits stay in `tests/integration/<feature>/`. Up here, assert
   on what the client sees: status, headers, cookies, the problem `code`.
3. **Drive the journey through HTTP.** Seed the world with gateways and the
   persona fixtures, then make every step of the journey a request.
   `sign_in(user)` mints a session for flows that only need to be signed in;
   `test_auth_session.py` is the one place the login form itself runs.
4. **Each test gets a fresh database.** The `http_container` fixture clones
   a migrated template (`CREATE DATABASE … TEMPLATE`) and drops it after the
   test, at about 0.2 s each. The rollback harness above can't serve here:
   the session store writes off the unit of work, on its own pool, so a
   shared savepoint would roll the login back with the request that made it.
   Writes commit for real and nothing needs cleanup.
5. **Ask for a 404 or 422 lower.** Validation and not-found mapping is unit
   territory (`tests/unit/presentation/`).

Add a test here when a new journey becomes critical, or when a wiring bug
escaped the lower tiers. Then name the gap it closes in the test's name.

## Fixtures

Reusable user fixtures (`visitor`, `visitor_with_ticket`, `superuser`, and one
per permission: `sync_operator`, `demo_seeder`, `settings_editor`,
`voting_manager`, `schedule_editor`, `feedback_reader`, `users_reader`,
`users_manager`) live in `tests/fixtures/users.py` and are registered as a plugin in
`tests/conftest.py`. The shared plumbing fixtures (`login`, `jobs`,
`uow`) live in `tests/integration/conftest.py` — see _Shared plumbing
fixtures_ above. Add shared setup in these places rather than copying it
between tests.

---

# Frontend

Vitest, run with `just frontend-test` (`pnpm --dir frontend test`) and in CI
alongside the other frontend gates.

Config lives in the `test` block of `frontend/vite.config.ts`, not a
`vitest.config.ts` of its own — that is what the
[Svelte testing docs](https://svelte.dev/docs/svelte/testing) and `sv add
vitest` do, and it is load-bearing: tests run through the SvelteKit plugin, so
`#lib`/`$app` imports resolve and runes compile. `resolve.conditions` is set to
`['browser']` under `VITEST` so packages resolve their browser entry points even
though the runner is Node.

## What to test here

The frontend's testable surface is the **logic in `src/lib/`** — the modules
that encode a rule a reader cannot check by eye: text normalization and matching
(`utils/search.ts`), formatters and pluralization (`utils/formatters.ts`),
permission predicates (`utils/permissions.ts`), reachability
(`services/reachability.ts`). These are where a silent regression is expensive and
a test is nearly free.

That includes the **rune modules** (`services/*.svelte.ts`,
`utils/cooldown.svelte.ts` and friends): name the test `*.svelte.test.ts` and
`$state`/`$derived`/`$effect` are available inside it. Effects need
`$effect.root` and a `flushSync()` to run synchronously — the
[Svelte testing docs](https://svelte.dev/docs/svelte/testing) show the pattern.
Reading a `$derived` directly from test scope only captures its initial value;
pass a getter (`() => count`) into the module under test, as those examples do.

Components, routes and `load` functions are **not** covered: the runner has no
DOM environment, deliberately. Adding one is a real decision (jsdom or Vitest
browser mode, plus `@testing-library/svelte` if you want it), so make it a
considered change and update this section rather than bolting it on — see
[ADR-0011](adr/0011-vitest-for-frontend-unit-tests.md). The Svelte docs' own
advice applies first, though: before reaching for a component test, check
whether the logic can be lifted out and tested without one.

The same judgement call as the backend applies: write a test when the change
encodes a rule that can break silently, skip it for copy, styling and config.

## Frontend unit coverage

Run `just frontend-test-cov` to print coverage totals and generate a per-file
HTML report at `frontend/coverage/index.html`. The report includes handwritten
TypeScript in `src/lib/` and route helpers, including files the tests never
import. It excludes declarations, generated code, test files and helpers,
vendored UI, and SvelteKit route entry points.

The frontend CI job publishes line and branch totals in its summary and uploads
the detailed report as `frontend-unit-coverage`. Use it to find logic that needs
stronger tests. Coverage has no minimum threshold. [ADR-0051](adr/0051-report-frontend-unit-coverage.md)

## Conventions

1. **Colocate**: `foo.ts` is tested by `foo.test.ts` in the same folder, and
   `foo.svelte.ts` by `foo.svelte.test.ts` — the `.svelte.` in the name is what
   makes runes available. Vitest collects `src/**/*.test.ts`, which covers both.
2. **Import explicitly** — `import { describe, expect, it } from 'vitest'`.
   Globals are off, so a test file's dependencies are visible at the top like
   any other module.
3. **Test the exported contract**, not the internals. `search.test.ts` exercises
   ё/е folding, diacritics and token order through `createSearchIndex` — the
   only export — so the helpers underneath stay free to change.
4. **Russian fixtures for Russian text.** The normalization rules exist for
   Cyrillic input; assert them with real Russian strings, not ASCII stand-ins.
5. Prettier and ESLint apply to test files like any other source file.

---

# Frontend E2E (Playwright)

A third frontend tier, run with `just frontend-e2e` (`pnpm --dir frontend e2e`).
Specs live in `frontend/e2e/`; the how-to for **writing** one is
[frontend/e2e/README.md](../frontend/e2e/README.md) — this section is the _why_
and the boundaries.

**What it's for.** The surface Vitest can't reach (node-only, ADR-0011): SPA
routing and guards, the service worker, offline / PWA behaviour, and real DOM
interaction. Playwright serves the adapter's production `build/` output so the
offline navigation test can install and exercise the worker. Other tests block
the worker to keep browser requests visible to Playwright's mocks. Abort mocked
API reads to exercise stale notices, online-only states, and queued logout.
Mocked routes can still fulfil requests under `context.setOffline`.

Two guards ride along on every spec: an **accessibility** scan
(`@axe-core/playwright`, WCAG 2.0/2.1/2.2 A/AA, light and dark theme) on key
screens, and a **console-error / uncaught-exception** guard that fails a test on a
silent browser error the visible assertions would miss. Specs are tagged
(`@smoke`, `@critical`, `@a11y`) for lane filtering. See the README for the
how-to. Full WCAG A/AA is enforced, contrast included — the suite drove the
muted-text and active-nav token fixes that got it there — and so is contrast axe
can't decide, which fails until a human checks it.

**Mocked, not full-stack — on purpose.** Each test mocks the backend over
`**/api/**` (typed off the generated hey-api types, so a drifted mock fails to compile).
Backend behaviour already has the
`@pytest.mark.integration` suite, and the frontend↔backend contract already has
the OpenAPI drift guards (`test_openapi_spec.py` + `frontend-check-api`). So the
E2E tier stays about the UI and mocks the rest: re-proving backend behaviour
through the browser would be slower and no more trustworthy than those guards.
Auth is faked by mocking
`/me` (the session cookie is HttpOnly and can't be forged in JS); a flow that
must prove the real login handshake or a persisted write belongs in a full-stack
run (boot the stack with `just run-infra` + the backend processes + `just
backend-seed-demo`), which is opt-in, not the default a session reaches for.

**Same Chromium everywhere.** Each Playwright version needs its own browser
builds ([docs](https://playwright.dev/docs/browsers)), so every environment runs
the build the pinned `@playwright/test` expects. CI uses the version-matched Playwright container image.
In a fresh local or web environment, install it explicitly with
`pnpm --dir frontend exec playwright install chromium`, and repeat after a
Playwright bump. The environment's preinstalled Chromium may not match our pin.

**iOS Safari.** Chromium can't stand in for WebKit, and the app is mobile-first
with an iPhone-heavy audience, so there is also a `mobile-webkit` (iPhone 14)
project. WebKit is opt-in outside CI, so the config runs it only where Playwright's
WebKit build for the pinned version is installed — `just
frontend-e2e-install-webkit` once (also in a web session), then `just frontend-e2e`
includes it. CI includes WebKit in its image and always runs it, so a missing browser there fails
the job instead of silently dropping the project.

**Required in CI.** On frontend PRs, pushes to main, release tags and manual
runs, `ci.yml` runs Chromium and WebKit in parallel. Each job builds the app,
uses two workers, retries failures once and uploads its own report. Both jobs
must pass for `CI success`.

Every frontend PR runs all mobile Chromium tests. Desktop Chromium covers
the shell, responsive layout, the notification bell and accessibility. Mobile
WebKit covers selected browser interactions and critical journeys. Pushes to
main, release tags and manual runs run the full device matrix. See the
[device selection guide](../frontend/e2e/README.md#devices) for tags and
local commands.

Backend CI uses `uv sync --locked` and `uv run --locked` so stale lockfiles fail
without being rewritten ([uv lockfile semantics](https://docs.astral.sh/uv/concepts/projects/sync/)).
Gitleaks scans the PR commit range, including secrets removed by later commits.
Main pushes, release tags, and manual runs scan all history reachable from the
checked commit. The checkout fetches full history for these scans.
`.gitleaksignore` exempts one synthetic token example in a historical vendored
skill by its exact finding fingerprint.
