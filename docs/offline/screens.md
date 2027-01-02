# Offline screens and connectivity

[Offline guide](../offline.md) · [All tasks](../README.md)

## Screens offline

Use `useQueryView` and `QueryState` to distinguish a first load, a failed request and a missing offline copy. Render saved results with `StaleDataNotice` during disruption. Guides and maps ship with the client. Programme and account data depend on [persisted queries](persistence.md).

Hide the ballot when voting cannot reach the API. Only the quest station can operate offline among staff tools. Use `useOfflineWriteGate` to explain blocked online actions on otherwise usable pages. Only [allowlisted mutations](writes.md) may wait for reconnect.

Offline logout clears private data immediately. [identity.ts](../../frontend/src/lib/services/identity.ts) records pending revocation so a restart or another tab cannot restore the account. Complete revocation before login or replay. A rejected session and an unavailable identity check have different meanings. Keep cached identity on connection failures.

## Connectivity

[connection.ts](../../frontend/src/lib/services/connection.ts) drives TanStack's online manager. A browser offline event stops replay immediately. A network failure triggers a health probe with a short confirmation window for a sleeping radio. On reconnect, check health, settle logout and refresh identity before resuming the queue and warming saved queries.

[useConnectionMonitor](../../frontend/src/lib/services/useConnectionMonitor.ts) runs once in the app root. It handles visibility, browser connectivity, cross-tab logout and polling. Polling backs off from 3 to 30 seconds. The identity check has a 3.5-second deadline so a protected link can offer a retry. Preserve its destination through recovery. Bound other API requests with [transport deadlines](../../frontend/src/lib/api/transport.ts).
