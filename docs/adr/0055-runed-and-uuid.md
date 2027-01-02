# ADR-0055: Use Runed for timers and uuid for client IDs

- **Status:** Accepted for UUIDv7 client IDs. [ADR-0072](0072-vue-client.md) replaces Runed with VueUse.
- **Date:** 2026-12-13
- **Deciders:** Project maintainers

## Context

Four screens debounce searches. Login uses a countdown, and three forms
generate UUIDv7 IDs for retryable creates. Both Runed and uuid already appear
in the lockfile. Maintaining local timers and UUID encoding duplicates their work.

## Decision

Declare Runed and uuid as direct dependencies. Use Runed for debouncing and
intervals. Keep navigation and cancellation rules in `useSearchInput`.
Generate IDs with `v7` from uuid and reuse each ID across retries as described
in [ADR-0034](0034-client-generated-ids-for-unkeyed-creates.md).

## Consequences

The application owns the lifetime of each search and create intent. Check
cancellation behavior when upgrading Runed. A canceled search must never
navigate back to a page the user left. The API still requires UUIDv7.
