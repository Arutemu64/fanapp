# PWA, offline & sync

> [!NOTE]
> How the app keeps working on a bad or absent connection: the service worker and app shell, the saved (persisted) queries, the queued writes, reachability, and what the screens say about all of it. The decisions behind it are ADRs [0016](adr/0016-workbox-precaching-via-vite-pwa.md)/[0020](adr/0020-workbox-precache-list-from-app-manifest.md) (Workbox), [0021](adr/0021-tanstack-query-for-server-state.md) (TanStack Query + persistence), [0022](adr/0022-createmutation-for-writes.md) (mutations), [0033](adr/0033-indexeddb-persister-without-json.md) (the IndexedDB persister), [0034](adr/0034-client-generated-ids-for-unkeyed-creates.md) (client IDs), and [0038](adr/0038-offline-write-queue-for-idempotent-writes.md) (the write queue). The rest of the frontend lives in [frontend.md](frontend.md).

The persisted `GET /api/config` response includes the venue timezone and notification capabilities. Older entries remain readable. Until a valid timezone arrives, display times use Moscow and venue time editors stay unavailable. Missing capabilities disable enrollment. The root layout refreshes this query after restore and on reconnect.

## Rules at a glance

- **Design for hours offline with short Wi-Fi windows.** That is what a Russian mobile shutdown looks like at a venue ([venue connectivity](offline/network.md)): sync fast whenever a window opens, save what attendees need before they leave Wi-Fi, never trust `navigator.onLine`.
- **One answer to "are we online?"** — `reachability` (an active probe), never `navigator.onLine`. It drives TanStack's `onlineManager`.
- **Every API request has a deadline** (`REQUEST_TIMEOUT_MS`, 15s, in `fetchRecordingConnectionFailures`), so a blocked connection fails as "no answer" instead of hanging.
- **A screen works offline only by joining the allowlist** (`OFFLINE_QUERY_KEYS`). Never by default.
- **A write queues only if it is safe to send twice and joins `QUEUED_WRITES`.** Everything else stays online-only and is gated with `offlineWriteGate` (or a page-level online-only state).
- **Bump `QUERY_CACHE_BUSTER` with every breaking change to saved data**, in the same change ([cache buster](offline/persistence.md#cache-buster)). A deploy without one keeps the saved cache and the queued writes.
- **Stale data is quiet until it is old enough to mislead.** One "Обновлено …" line, then the warning.
- **User-scoped offline state (saved queries, queued writes) is reset by `Session`** on every identity transition.

## Task guides

- [Venue connectivity](offline/network.md) <a name="the-network-we-design-for"></a>
- [Service worker and app shell](offline/worker.md) <a name="service-worker--app-shell"></a>
- [Persisted queries and cache invalidation](offline/persistence.md) <a name="saved-data-persisted-queries"></a> <a name="cache-buster"></a> <a name="warm-up-save-before-the-network-goes"></a> <a name="stale-notices-quiet-first-loud-with-age"></a>
- [Queued mutations](offline/writes.md) <a name="queued-writes"></a> <a name="write-queue"></a>
- [Offline screens and connectivity](offline/screens.md) <a name="screens-offline"></a> <a name="connectivity"></a>
