# Queued mutations

[Offline guide](../offline.md) · [All tasks](../README.md)

## Queued writes

### Write queue

Some writes wait out a lost connection instead of failing ([ADR-0038](../adr/0038-offline-write-queue-for-idempotent-writes.md)). A write joins `QUEUED_WRITES` (`#lib/api/writeQueue.ts`) only when sending it twice is harmless:

| Write               | Why a resend is safe                                                                       | Screen             |
| ------------------- | ------------------------------------------------------------------------------------------ | ------------------ |
| Quest award         | client-generated `award_id` (ADR-0034): a replay returns the original award                | `AwardForm`        |
| Subscribe to an act | one subscription per user and act: a replay's `SUBSCRIPTION_ALREADY_EXISTS` counts as done | `SubscribeModal`   |
| Unsubscribe         | targets one subscription: a replay's `SUBSCRIPTION_NOT_FOUND` counts as done               | `UnsubscribeModal` |
| Feedback            | client-generated `feedbackId` (ADR-0034) and matching author and text                      | feedback page      |

Votes, profile and account edits, auth and every other staff tool stay online-only (ADR-0022): their state can change while they wait (a voting window closes), or the person needs the answer while the screen is open.

How it works — TanStack's own paused mutations, not a hand-written outbox:

- **Defaults per key.** `registerQueuedWrites` (root load, before the restore) sets `networkMode: 'online'` (the app default is `always`), `retry` for as long as there is no API answer (an API error fails at once), the `mutationFn` and the invalidation. A write restored after a restart has only its key and variables, so it takes all of this from the defaults ([TanStack, persisting offline mutations](https://tanstack.com/query/latest/docs/framework/react/guides/mutations)). Components build their mutation from `queued…Options()` and must not add an `onSuccess`, which would replace the default's invalidation.
- **Pause and hand-off.** Offline (by the probe that drives `onlineManager`) the mutation pauses. `handOffWhenQueued` (`#lib/api/queuedWrite.svelte.ts`) then tells the person when it will go out («Подпишем, когда появится связь»), lets the screen move on, and `reset()`s the observer so the screen's own callbacks never fire for it.
- **Outcome from one place.** `watchQueuedWrites` (root layout) reports how a write that waited ended — a success toast, or the action named alongside the server's reason — wherever the person is by then, even after a restart.
- **Saved and resumed.** `shouldPersistMutation` keeps each allowlisted write while pending, including in flight and during retry delays. Queue changes and account cleanup start an IndexedDB write immediately. Other changes share a one-second timer. The root layout [flushes on hide](https://developer.mozilla.org/en-US/docs/Web/API/Document/visibilitychange_event) as a best effort. A browser can still exit before a transaction commits.
- **Restart.** The persister marks interrupted attempts paused so TanStack's `resumePausedMutations()` can restart them. Treat an interrupted subscribe as possibly delivered. Only a paused subscribe with no attempts can be cancelled locally. `isWaitingWrite` limits the banner and deferred completion toasts to writes that actually paused.
- **Shown while waiting.** A queued subscription appears at once on the card, marked «Ждёт связи», through `useQueuedSubscriptionChanges` + `mergeSubscriptions`; unsubscribing it before it was ever sent cancels it in the queue (`cancelQueuedSubscribe`); one that already failed an attempt may have landed with its answer lost, so it is not cancelled and the dialog says it is still sending. An act's subscribe and unsubscribe share a mutation `scope`, so they go out in the order they were made rather than in parallel ([TanStack, mutation scopes](https://tanstack.com/query/latest/docs/framework/react/guides/mutations#mutation-scopes)). The connection banner counts the waiting writes («2 действия ждут отправки»).
- **Quest station offline.** The player lookup needs the server, so offline (or when the lookup gets no answer) a scanned code becomes an `UnverifiedPlayer` — the ID alone, no name or balance — and the award queues; the server checks the ID when it is sent.
- **Reset on identity change.** Drop queued writes on logout, expiry or an account switch. Discard restored writes before replay if logout is pending or the snapshot lacks a user. Removing a mutation leaves its retry timer alive, so each attempt checks queue membership, identity and pending logout. The server checks [the expected account](../api.md) against the session cookie in case another tab signed in.
- **Not Workbox Background Sync.** Safari and Firefox don't support the Background Sync API ([caniuse](https://caniuse.com/background-sync)), and it would put API requests through the service worker, which never handles them. TanStack DB's offline transactions ([docs](https://tanstack.com/db/latest/docs/guides/offline-transactions)) solve a bigger problem than four idempotent writes.
