# Offline access and sync

The [service worker](offline/worker.md) loads the app shell.
[Persisted queries](offline/persistence.md) supply saved data.
Only [safe writes](offline/writes.md) can wait for a connection.

The persisted `GET /api/config` response includes the venue timezone and notification capabilities. Older entries remain readable. Until a valid timezone arrives, display times use Moscow and venue time editors stay unavailable. Missing capabilities disable enrollment. The connection monitor refreshes this query after restore and on reconnect.

## Rules at a glance

- **Plan for hours offline.** Save what attendees need before they leave Wi-Fi and sync when a connection returns.
- **Check the API with `connection.ts`.** Its active probe drives TanStack’s `onlineManager`. The browser’s `navigator.onLine` cannot confirm API access.
- **Every API request has a deadline** (`REQUEST_TIMEOUT_MS`, 15s, in `fetchRecordingConnectionFailures`), so a blocked connection fails as "no answer" instead of hanging.
- **A screen works offline only by joining the allowlist** (`OFFLINE_QUERY_KEYS`). Never by default.
- **A write queues only if it is safe to send twice and joins `QUEUED_WRITES`.** Everything else stays online-only and is gated with `useOfflineWriteGate` (or a page-level online-only state).
- **Bump `QUERY_CACHE_BUSTER` with every breaking change to saved data**, in the same change ([cache buster](offline/persistence.md#cache-buster)). A deploy without one keeps the saved cache and the queued writes.
- **Stale data is quiet until it is old enough to mislead.** One "Обновлено …" line, then the warning.
- **User-scoped offline state (saved queries, queued writes) is reset by `useSessionStore`** on every identity transition.

## Task guides

- [Venue connectivity](offline/network.md)
- [Service worker and app shell](offline/worker.md)
- [Persisted queries and cache invalidation](offline/persistence.md)
- [Queued mutations](offline/writes.md)
- [Offline screens and connectivity](offline/screens.md)
