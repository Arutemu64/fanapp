# Architecture decisions

Use the [task guides](../README.md) for current behavior and commands.
Older records can describe retired code even when the principle still applies.
A record explains why we made a choice. Its status says which parts still apply.

## When to write an ADR

Record choices with lasting effects on architecture, contracts, deployment,
security, reliability or data integrity. Include costly reversals and contested
trade-offs. Explain routine package and tooling choices in the PR.

Copy the [template](template.md), take the next permanent number and use
`NNNN-short-title.md`. Add the proposal below. When the decision is made,
update its status and move its entry to the relevant section.

Preserve accepted reasoning. When a decision changes, link the new record
to the old one and update the old status with its successor. For a partial
replacement, say what still applies. Move fully superseded, deprecated or
rejected records to history. Keep file paths stable.

## Current decisions

### Backend and data

- [0069 · Feature folders and EF Core](0069-backend-features.md)
- [0052 · When to use domain models and interfaces](0052-selective-ports-and-domain-models.md)
- [0047 · PostgreSQL for shared state](0047-postgres-replaces-redis.md)
- [0065 · Local caches for public reads](0065-public-read-caches.md)
- [0062 · Infrastructure libraries](0062-dotnet-infrastructure.md)
- [0063 · Protocol libraries and application limits](0063-dotnet-library-boundaries.md)

### Accounts and permissions

- [0012 · OAuth callbacks and provider subjects](0012-single-oauth-callback-keyed-on-the-oidc-subject.md)
- [0013 · Social sign-in and unlink rules](0013-provider-agnostic-social-identity-flows.md)
- [0037 · Self-hosted ALTCHA](0037-self-hosted-altcha-over-yandex-smartcaptcha.md)
- [0059 · Server-side sessions and Argon2id](0059-dotnet-authentication.md)
- [0061 · SMTP delivery with MailKit](0061-dotnet-mailkit.md)
- [0066 · Automation without user accounts](0066-automation-origin.md)

### Jobs and notifications

- [0010 · Run status for HTTP jobs](0010-http-triggered-background-jobs.md)
- [0040 · Commands and events](0040-commands-separate-from-domain-events.md)
- [0041 · Batch inbox inserts](0041-notification-fan-out-stores-in-chunks.md)
- [0042 · When a mailing finishes](0042-mailing-finishes-with-its-last-chunk.md)
- [0053 · Transactional jobs and live signals](0053-transactional-postgres-jobs.md)
- [0060 · Wolverine workers in the API](0060-dotnet-jobs.md)

### Festival features

- [0014 · Schedule timing](0014-cache-the-schedule-in-redis-with-etag.md)
- [0026 · Schedule blocks](0026-schedule-blocks-as-block-start-entries.md)
- [0043 · Estimated wait times](0043-estimate-the-wait-to-an-act-from-planned-durations.md)
- [0048 · FestEngine stage updates](0048-festengine-drives-the-stage-over-standard-webhooks.md)
- [0035 · Quest award ledger](0035-quest-points-as-an-award-ledger.md)
- [0025 · Avatar seeds](0025-dicebear-avatars-from-a-stored-seed.md)
- [0028 · Guide articles](0028-mdsvex-for-guide-articles.md)
- [0029 · SVG floor plans](0029-inline-svg-floor-plans.md)
- [0032 · Camera scanning](0032-zxing-wasm-for-camera-scanning.md)
- [0036 · QR codes](0036-uqr-for-qr-generation.md)

### API and client data

- [0017 · Generated API client](0017-hey-api-for-the-frontend-api-client.md)
- [0023 · Feed pagination](0023-keyset-cursor-pagination-for-feeds.md)
- [0024 · User directory pagination](0024-keyset-paging-for-the-users-directory.md)
- [0034 · Client-generated create IDs](0034-client-generated-ids-for-unkeyed-creates.md)
- [0044 · Problem details](0044-errors-as-rfc-9457-problem-details.md)
- [0021 · Server state with TanStack Query](0021-tanstack-query-for-server-state.md)
- [0022 · Mutations](0022-createmutation-for-writes.md)
- [0033 · IndexedDB persistence](0033-indexeddb-persister-without-json.md)
- [0038 · Queued offline writes](0038-offline-write-queue-for-idempotent-writes.md)

### Frontend

- [0072 · Vue client and offline shell](0072-vue-client.md)
- [0007 · Client rendering](0007-client-rendered-spa-frontend.md)
- [0027 · Localized copy](0027-paraglide-js-for-user-facing-copy.md)
- [0031 · Type-aware linting](0031-strict-type-aware-linting.md)
- [0055 · Timers and UUIDs](0055-runed-and-uuid.md)

### Deployment, testing and maintenance

- [0071 · Bundle the SPA and API](0071-bundled-spa.md)
- [0070 · Database ownership and administration](0070-database-owner.md)
- [0064 · Single ASP.NET Core deployment](0064-aspnet-deployment.md)
- [0057 · Deployment preflight](0057-deployment-preflight.md)
- [0011 · Vitest](0011-vitest-for-frontend-unit-tests.md)
- [0051 · Frontend coverage](0051-report-frontend-unit-coverage.md)
- [0067 · Backend coverage](0067-backend-coverage.md)
- [0045 · Git hooks](0045-prek-runs-the-git-hooks.md)
- [0001 · Keep a decision log](0001-record-architecture-decisions.md)
- [0068 · Which decisions to record](0068-significant-decisions.md)

## Historical decisions

These records explain earlier implementations. Follow the status links for
their replacements.

- [0030 · Tailwind checks](0030-tailwind-class-linting.md)
- [0050 · Opt-in Svelte diagnostics](0050-opt-in-svelte-devtools.md)
- [0020 · Workbox precache manifest](0020-workbox-precache-list-from-app-manifest.md)
- [0002 · Hexagonal layers](0002-hexagonal-ddd-layering.md)
- [0003 · Gateway ports](0003-persistence-gateways-over-repositories.md)
- [0004 · Outbox relay](0004-transactional-outbox-for-domain-events.md)
- [0005 · Protocol subclasses](0005-ports-as-protocol-with-explicit-adapter-subclassing.md)
- [0006 · Dishka](0006-dishka-for-dependency-injection.md)
- [0008 · Request-time schedule timing](0008-schedule-timing-computed-in-application-layer.md)
- [0009 · SmartCaptcha](0009-yandex-smartcaptcha-over-cloudflare-turnstile.md)
- [0015 · Outbox wakeups](0015-listen-notify-wakes-the-outbox-relay.md)
- [0016 · vite-pwa integration](0016-workbox-precaching-via-vite-pwa.md)
- [0018 · psycopg](0018-psycopg-3-as-the-postgres-driver.md)
- [0019 · PhotoSwipe](0019-photoswipe-for-the-map-viewer.md)
- [0039 · uvloop and httptools](0039-uvloop-and-httptools.md)
- [0046 · NATS schedules](0046-nats-message-schedules-replace-apscheduler.md)
- [0049 · cosplay2py](0049-cosplay2py-for-cosplay-sync.md)
- [0054 · Python webhook verifier](0054-standardwebhooks-for-festengine.md)
- [0056 · PostgreSQL cutover proposal](0056-postgres-19-cutover.md)
- [0058 · Isolated development stack](0058-dotnet-foundation.md)
