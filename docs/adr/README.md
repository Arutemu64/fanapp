# Architecture Decision Records (ADR)

This directory holds the project's Architecture Decision Records — short,
immutable documents that capture **why** a significant architectural choice was
made, the context around it, and the consequences we accepted. `AGENTS.md` and
the guides in [`docs/`](../) describe how the system works _today_; ADRs explain
_why it got that way_ and _what we rejected_ — the reasoning that would
otherwise live only in someone's head.

## When to write an ADR

Write one when a change:

- introduces a new external dependency or vendor integration,
- changes the deployment topology or a runtime boundary,
- picks a pattern or convention that would be **expensive to reverse**, or
- resolves a genuinely contested trade-off worth remembering.

Routine changes do **not** need an ADR. If a skill or guide that has never seen
this repo could already state the rule, it belongs in a `docs/*.md` guide, not
here.

## Format

We use a lightweight [Nygard-style](https://cognitect.com/blog/2011/11/15/documenting-architecture-decisions)
/ [MADR](https://adr.github.io/madr/)-inspired template: **Context → Decision →
Consequences**, with a status header. Keep each ADR to roughly one screen and
focused on a **single** decision. Copy [`template.md`](template.md) to start.

## Lifecycle

ADRs are **immutable once Accepted**. To change a past decision, write a _new_
ADR that supersedes the old one, and update the old one's status to
`Superseded by ADR-NNNN`. Never rewrite the reasoning of an accepted record —
git history and the supersession chain are the archive.

Statuses: `Proposed` → `Accepted` / `Rejected` → `Superseded` / `Deprecated`.

## Naming

`NNNN-kebab-case-title.md`, zero-padded, monotonically increasing. The number is
permanent — it is how other ADRs and commits reference the decision.

## Index

| ADR                                                                 | Title                                                                        | Status                                                                                                          |
| ------------------------------------------------------------------- | ---------------------------------------------------------------------------- | --------------------------------------------------------------------------------------------------------------- |
| [0001](0001-record-architecture-decisions.md)                       | Record architecture decisions                                                | Accepted                                                                                                        |
| [0002](0002-hexagonal-ddd-layering.md)                              | Hexagonal + DDD layering with enforced boundaries                            | Accepted, port requirement superseded by [0052](0052-selective-ports-and-domain-models.md)                      |
| [0003](0003-persistence-gateways-over-repositories.md)              | Persistence gateways over repositories (no CQRS split)                       | Accepted, gateway port requirement superseded by [0052](0052-selective-ports-and-domain-models.md)              |
| [0004](0004-transactional-outbox-for-domain-events.md)              | Transactional outbox for domain-event delivery                               | Superseded by [0053](0053-transactional-postgres-jobs.md)                                                       |
| [0005](0005-ports-as-protocol-with-explicit-adapter-subclassing.md) | Ports as `Protocol` with explicit adapter subclassing                        | Accepted, port scope narrowed by [0052](0052-selective-ports-and-domain-models.md)                              |
| [0006](0006-dishka-for-dependency-injection.md)                     | Dishka for dependency injection                                              | Accepted                                                                                                        |
| [0007](0007-client-rendered-spa-frontend.md)                        | Client-rendered SvelteKit SPA frontend                                       | Accepted                                                                                                        |
| [0008](0008-schedule-timing-computed-in-application-layer.md)       | Absolute schedule times computed in the application layer                    | Superseded by [0014](0014-cache-the-schedule-in-redis-with-etag.md)                                             |
| [0009](0009-yandex-smartcaptcha-over-cloudflare-turnstile.md)       | Yandex SmartCaptcha over Cloudflare Turnstile                                | Superseded by [0037](0037-self-hosted-altcha-over-yandex-smartcaptcha.md)                                       |
| [0010](0010-http-triggered-background-jobs.md)                      | HTTP-triggered background jobs use a status row, outbox and durable consumer | Accepted; the command-as-event superseded by [0040](0040-commands-separate-from-domain-events.md)               |
| [0011](0011-vitest-for-frontend-unit-tests.md)                      | Vitest for frontend unit tests                                               | Accepted                                                                                                        |
| [0012](0012-single-oauth-callback-keyed-on-the-oidc-subject.md)     | One OAuth callback per provider, identity keyed on the OIDC subject          | Accepted                                                                                                        |
| [0013](0013-provider-agnostic-social-identity-flows.md)             | Provider-agnostic social identity flows, last-sign-in-method unlink rule     | Accepted                                                                                                        |
| [0014](0014-cache-the-schedule-in-redis-with-etag.md)               | Cache the schedule in Redis with an ETag; drop request-time schedule timing  | Accepted; the Redis cache superseded by [0047](0047-postgres-replaces-redis.md)                                 |
| [0015](0015-listen-notify-wakes-the-outbox-relay.md)                | LISTEN/NOTIFY wakes the outbox relay, polling stays the backstop             | Superseded by [0053](0053-transactional-postgres-jobs.md)                                                       |
| [0016](0016-workbox-precaching-via-vite-pwa.md)                     | Workbox precaching via vite-pwa for the service worker                       | Superseded by [0020](0020-workbox-precache-list-from-app-manifest.md)                                           |
| [0017](0017-hey-api-for-the-frontend-api-client.md)                 | `@hey-api/openapi-ts` for the frontend API client                            | Accepted; per-call client superseded by [0021](0021-tanstack-query-for-server-state.md)                         |
| [0018](0018-psycopg-3-as-the-postgres-driver.md)                    | psycopg 3 as the PostgreSQL driver                                           | Accepted                                                                                                        |
| [0019](0019-photoswipe-for-the-map-viewer.md)                       | PhotoSwipe for the map viewer                                                | Superseded by [0029](0029-inline-svg-floor-plans.md)                                                            |
| [0020](0020-workbox-precache-list-from-app-manifest.md)             | Workbox precache list from `$app/manifest`, without vite-pwa                 | Accepted                                                                                                        |
| [0021](0021-tanstack-query-for-server-state.md)                     | TanStack Query for server state, persisted to IndexedDB                      | Accepted; mutations superseded by [0022](0022-createmutation-for-writes.md)                                     |
| [0022](0022-createmutation-for-writes.md)                           | `createMutation` for writes, online-only                                     | Accepted; offline pause for four writes superseded by [0038](0038-offline-write-queue-for-idempotent-writes.md) |
| [0023](0023-keyset-cursor-pagination-for-feeds.md)                  | Keyset cursor pagination for the infinite feeds                              | Accepted; users-directory alternative superseded by [0024](0024-keyset-paging-for-the-users-directory.md)       |
| [0024](0024-keyset-paging-for-the-users-directory.md)               | Keyset paging for the users directory; bounded sets stay unpaged             | Accepted                                                                                                        |
| [0025](0025-dicebear-avatars-from-a-stored-seed.md)                 | DiceBear avatars drawn in the browser from a stored seed                     | Accepted                                                                                                        |
| [0026](0026-schedule-blocks-as-block-start-entries.md)              | Schedule blocks as block-start entries                                       | Accepted                                                                                                        |
| [0027](0027-paraglide-js-for-user-facing-copy.md)                   | Paraglide JS for user-facing copy                                            | Accepted                                                                                                        |
| [0028](0028-mdsvex-for-guide-articles.md)                           | mdsvex for guide articles                                                    | Accepted                                                                                                        |
| [0029](0029-inline-svg-floor-plans.md)                              | Inline SVG floor plans instead of poster images                              | Accepted                                                                                                        |
| [0030](0030-tailwind-class-linting.md)                              | Lint Tailwind classes against the design system                              | Accepted                                                                                                        |
| [0031](0031-strict-type-aware-linting.md)                           | Strict type-aware linting as a guardrail for generated code                  | Accepted                                                                                                        |
| [0032](0032-zxing-wasm-for-camera-scanning.md)                      | ZXing (WebAssembly) for camera barcode scanning, precached                   | Accepted                                                                                                        |
| [0033](0033-indexeddb-persister-without-json.md)                    | A hand-written IndexedDB persister, without JSON                             | Accepted                                                                                                        |
| [0034](0034-client-generated-ids-for-unkeyed-creates.md)            | Client-generated IDs for creates without a natural key                       | Accepted                                                                                                        |
| [0035](0035-quest-points-as-an-award-ledger.md)                     | Quest points as an append-only award ledger                                  | Accepted                                                                                                        |
| [0036](0036-uqr-for-qr-generation.md)                               | uqr for drawing QR codes                                                     | Accepted                                                                                                        |
| [0037](0037-self-hosted-altcha-over-yandex-smartcaptcha.md)         | Self-hosted ALTCHA over Yandex SmartCaptcha                                  | Accepted                                                                                                        |
| [0038](0038-offline-write-queue-for-idempotent-writes.md)           | An offline write queue for idempotent writes                                 | Accepted                                                                                                        |
| [0039](0039-uvloop-and-httptools.md)                                | uvloop and httptools for the backend's event loop and HTTP parser            | Accepted                                                                                                        |
| [0040](0040-commands-separate-from-domain-events.md)                | Commands are a separate message type from domain events                      | Accepted                                                                                                        |
| [0041](0041-notification-fan-out-stores-in-chunks.md)               | A notification fan-out stores in chunks and sends in parallel                | Accepted; the progress counter superseded by [0042](0042-mailing-finishes-with-its-last-chunk.md)               |
| [0042](0042-mailing-finishes-with-its-last-chunk.md)                | A mailing finishes with its fan-out's last chunk                             | Accepted                                                                                                        |
| [0043](0043-estimate-the-wait-to-an-act-from-planned-durations.md)  | Estimate the wait to an act from planned durations                           | Accepted                                                                                                        |
| [0044](0044-errors-as-rfc-9457-problem-details.md)                  | Errors as RFC 9457 problem details                                           | Accepted                                                                                                        |
| [0045](0045-prek-runs-the-git-hooks.md)                             | prek runs the git hooks                                                      | Accepted                                                                                                        |
| [0046](0046-nats-message-schedules-replace-apscheduler.md)          | NATS message schedules replace APScheduler, the worker hosts the relay       | Superseded by [0053](0053-transactional-postgres-jobs.md)                                                       |
| [0047](0047-postgres-replaces-redis.md)                             | PostgreSQL replaces Redis; drop the schedule cache and presence              | Accepted                                                                                                        |
| [0048](0048-festengine-drives-the-stage-over-standard-webhooks.md)  | FestEngine drives the stage over Standard Webhooks                           | Accepted                                                                                                        |
| [0049](0049-cosplay2py-for-cosplay-sync.md)                         | Use cosplay2py for Cosplay2 sync                                             | Accepted                                                                                                        |
| [0050](0050-opt-in-svelte-devtools.md)                              | Use opt-in Svelte DevTools for runtime diagnostics                           | Accepted                                                                                                        |
| [0051](0051-report-frontend-unit-coverage.md)                       | Report frontend unit coverage                                                | Accepted                                                                                                        |
| [0052](0052-selective-ports-and-domain-models.md)                   | Selective ports and domain models                                            | Accepted                                                                                                        |
| [0053](0053-transactional-postgres-jobs.md)                         | Transactional PostgreSQL jobs and live updates                               | Accepted                                                                                                        |
| [0054](0054-standardwebhooks-for-festengine.md)                     | Use standardwebhooks for FestEngine verification                             | Accepted                                                                                                        |
| [0055](0055-runed-and-uuid.md)                                      | Use Runed for timers and uuid for client IDs                                 | Proposed                                                                                                        |
| [0056](0056-postgres-19-cutover.md)                                 | Restore PostgreSQL 18 into a fresh Compose project                           | Proposed                                                                                                        |
| [0057](0057-deployment-preflight.md)                                | Validate deployment configuration in the target image                        | Proposed                                                                                                        |
| [0058](0058-dotnet-foundation.md)                                   | Develop the .NET API against an isolated database                            | Proposed                                                                                                        |
| [0059](0059-dotnet-authentication.md)                               | Verify transferred credentials in the .NET API                               | Proposed                                                                                                        |
| [0060](0060-dotnet-jobs.md)                                         | Run Wolverine jobs in the .NET API                                           | Proposed                                                                                                        |
| [0061](0061-dotnet-mailkit.md)                                      | Use MailKit for SMTP login and confirmation codes                            | Proposed                                                                                                        |
| [0062](0062-dotnet-infrastructure.md)                               | Use maintained libraries for .NET API infrastructure                         | Proposed                                                                                                        |
| [0063](0063-dotnet-library-boundaries.md)                           | Delegate .NET protocol handling to libraries                                 | Proposed                                                                                                        |
| [0064](0064-aspnet-deployment.md)                                   | Deploy ASP.NET Core as the FAN FAN backend                                   | Accepted                                                                                                        |
| [0065](0065-public-read-caches.md)                                  | Cache public reads in each API process                                       | Proposed                                                                                                        |
| [0066](0066-automation-origin.md)                                   | Record automated changes without user accounts                               | Proposed                                                                                                        |
| [0067](0067-backend-coverage.md)                                    | Report backend coverage in CI                                                | Proposed                                                                                                        |
