# Configuration and dependency injection

[Backend guide](../backend.md) · [All tasks](../README.md)

## Config vs settings

Two different things wear these two words, and the split is deliberate — keep it when you name a new value or decide where one lives.

- **Config** — _static, operator-owned, boot-time, read-only at runtime._ Read from `.env` into `EnvConfig` (`adapters/config/models.py`) and its per-domain slices (`WebConfig`, `SchedulerConfig`, …). Holds secrets and infra endpoints plus deployment posture and static tuning. Changing one means editing `.env` and restarting the process; it never mutates while the app runs.
- **Settings** — _dynamic, user-owned, runtime-editable, persisted._ Stored in the database and changed through the UI by an authenticated user: the singleton `AppSettings` aggregate (`core/models/app_settings.py`, one row `id==1`) an organizer edits at `/settings`, and per-user `UserSettings`. A change takes effect immediately (and, for `AppSettings`, fans out over SSE) with no redeploy.

The API, CLI and worker call `get_config()` at startup. The worker health check and Alembic's environment fallback call `get_database_config()`, which only validates `DB__*`. Both loaders use [Pydantic Settings](https://docs.pydantic.dev/latest/concepts/pydantic_settings/). Process variables override the selected file, which overrides model defaults. Set `ENV_FILE` in the process to select a file instead of the checkout's root `.env`. Compose injects variables directly. The shared file also contains frontend and build keys, so unknown keys are ignored. The template test checks active backend keys against the fields Pydantic actually loaded.

Host processes default to `127.0.0.1:8000` for HTTP and `localhost:5432` for PostgreSQL.
Compose supplies the container addresses. Relative push key paths resolve from
the repository root. Production defaults to secure cookies and rejects an
explicit insecure override.

`WEB__ENABLED_OAUTH_PROVIDERS` defaults to an empty list. Each enabled provider
needs its own client ID and secret. Delivery is independent. The composition
root selects Telegram delivery with `BOT__TOKEN` and VK delivery with both
`VK__GROUP_TOKEN` and `VK__GROUP_ID`. Legacy placeholder tokens leave delivery
disabled. Disabled adapters report `NotificationChannelUnavailable` and deny
VK message permission without creating HTTP clients. Other channels still work.

**Where does a new value go?** Ask who owns it and whether changing it needs a redeploy. A secret, an infra endpoint, or deployment posture → config. A product value a non-technical organizer flips during the event (e.g. `festival_starts_at`, `voting_enabled`) → settings. The two must **not** be merged: config carries secrets that must never reach a DB row or a client, and settings must change without an ops action — the friction between them is the point.

Two naming edges are intentional, not drift:

- **`GET /config` / `PublicConfigDTO`** serve a _projection of settings_, yet keep the "config" name because it is right from the **consumer's** side: to the unauthenticated SPA it is read-only bootstrap data fetched before login and cached on a cold/offline load. Server-side it is still sourced from `AppSettings`.
- **`LimitsConfig`** is a static-shaped tuning bundle nested _inside_ `AppSettings`; it is organizer-editable like the rest of the aggregate. The public/private visibility line is drawn at the read projection (the `PublicConfigDTO` allowlist), never by table layout — a field's visibility can change without a migration.

## Dependency Injection (Dishka)

- **DI Container**: Wired in `main/di.py` using Dishka providers (defined under `main/ioc/`).
- **Config narrowing**: `EnvConfig` (`adapters/config/models.py`) is the single settings aggregate, but a factory should depend on the **narrowest slice it needs**, never the whole aggregate. The composition root passes enabled messaging sections to their providers. Other providers unpack their own slices from `EnvConfig` (e.g. `TelegramProvider` → `TelegramConfig`, `MailProvider` → `MailConfig | None`, `PushProvider` → `PushConfig`, `VkProvider` → `VkConfig`, `CaptchaProvider` → `AltchaConfig | None`, `InteractorsProvider` → `NotificationConfig`). Only genuinely cross-cutting leaves (`WebConfig`, `DebugConfig`, `timezone`) plus the `EnvConfig` root itself stay in `ConfigProvider` (`main/ioc/config.py`). Each API, worker or CLI process loads `EnvConfig` once at startup. Logging, telemetry and the Dishka application context share that instance. `ConfigProvider` retrieves it with `from_context`.
- **Serialization**: The settings and realtime gateways each reuse a Pydantic `TypeAdapter` for their dataclass. The settings gateway excludes pending domain events when writing JSONB. TicketsCloud response models validate vendor JSON directly.
- **Router/Presenter Injection**: Use the `@inject` decorator and `FromDishka[...]` type annotations to inject interactors into routes or presenters. Do not use standard FastAPI `Depends(...)` for dependencies managed by Dishka.
  ```python
  from dishka import FromDishka
  from dishka.integrations.fastapi import inject

  @router.get("/voting/status")
  @inject
  async def get_voting_status(
      interactor: FromDishka[GetVotingStatus]
  ) -> VotingStatusDTO:
      return await interactor()
  ```
