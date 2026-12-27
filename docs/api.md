# API Integration Guide

How the SvelteKit frontend uses [`@hey-api/openapi-ts`](https://heyapi.dev/) to call the ASP.NET Core backend with typed requests, and [TanStack Query](https://tanstack.com/query/latest/docs/framework/svelte/overview) to cache what it reads. The frontend is a client-rendered SPA, so the browser talks to the backend directly.

The generator (config in `frontend/openapi-ts.config.ts`) emits, into `frontend/src/lib/api/generated/`, a typed **SDK** (one function per operation, in `sdk.gen.ts`), the **types** (`types.gen.ts`), a bundled **fetch client** (`client/`), and, from the [`@tanstack/svelte-query` plugin](https://heyapi.dev/openapi-ts/plugins/tanstack-query), the **query options and keys** for every operation (`@tanstack/svelte-query.gen.ts`: `getScheduleOptions()`, `getScheduleQueryKey()`, `listFeedbackInfiniteOptions()`, …). Each operation function returns `{ data, error, request?, response? }`. `data`/`error` are narrowed by the `error` discriminant; `request`/`response` are optional because a network failure produces no response. Output is run through Prettier by the generator (`output.postProcess`), so it stays formatted and is checked by the format gate like any other source.

## API contract and generation

ASP.NET Core owns the OpenAPI 3.2 contract. After changing endpoints or DTOs, run `just frontend-generate-api`
at the repository root. This exports [OpenAPI](../shared/openapi/openapi.json) from .NET
and regenerates the TypeScript client. Review and commit both generated diffs.
Run `just backend-test` to check the [contract snapshot](../backend/FanFan.Tests/Contracts/).
CI checks for stale client code with the same generator as `just frontend-check-api`.
`just backend-generate-openapi` exports only the snapshot. Neither generation
recipe needs a running API or database.

Use Minimal API binding, DataAnnotations, `TypedResults` and `ProducesProblem`
to describe endpoints. Use [PATCH validation attributes](../backend/FanFan.Api/Common/Validation/PatchValidation.cs)
on `PatchField<T>` to check supplied values. The OpenAPI transformer applies
the constraints to the schema for `T`.

### Browser authentication

The [transport](../frontend/src/lib/api/transport.ts) sets `X-FanFan-Client: web` on writes,
including anonymous login and uploads. Send this header in scripts too. A cross-origin
browser request must pass CORS preflight. The server checks any supplied `Origin`
against the configured origins. Provider webhooks have their own authentication.

- `POST /auth/login` accepts JSON with `email` and `password`.
- `POST /me/email` sends a code. Submit `{ "code": "123456" }` to `POST /me/email/confirm`
  in the same session.
- `POST /me/connections/{provider}` returns `authorizationUrl`. Navigate to it in
  the same browser. `DELETE` on that path removes the connection.
- `GET /me` exposes `recentlyAuthenticated` and `canRecoverPassword` on the account.
  Each social identity includes `canUnlink`. The server checks each change again.
  On `REAUTHENTICATION_REQUIRED`, sign in again before retrying.

See the [session and recovery rules](backend/accounts.md).

## One configured client, one query cache

There is **one** API client: the generated singleton in `client.gen.ts`. The generator's `runtimeConfigPath` points it at `#lib/api/clientConfig.ts`, which sets the base URL and `credentials: 'include'` before any call, so SDK functions and generated query options never take a `client` argument. The client holds configuration only — no user data. Its two response interceptors (reachability, session expiry) are registered by the root layout through `watchApiResponses(queryClient)`, which returns their teardown.

Everything the app **reads** goes through TanStack Query. The cache — the `QueryClient` — is the per-session state, so it is created in the root `+layout.ts` load and returned as `data.queryClient`, never as a module singleton ([TanStack's SvelteKit setup](https://tanstack.com/query/latest/docs/framework/svelte/ssr)). Components get it from context (`useQueryClient()`), loads from `await parent()`.

### 1. Components read with `createQuery`

Pass the generated options straight in; override only what the page needs (`enabled`, a custom `getNextPageParam`):

```svelte
<script lang="ts">
	import { createQuery } from '@tanstack/svelte-query';

	import { getScheduleOptions } from '#lib/api/generated/@tanstack/svelte-query.gen.js';

	const scheduleQuery = createQuery(() => getScheduleOptions());
</script>
```

The query renders the cached copy at once and refetches in the background (stale-while-revalidate: refetch on mount, on window focus and on reconnect once the copy is older than the client's 60s `staleTime`). The `staleTime` is what keeps a load's hover/tap prefetch from being refetched the moment the page mounts; live data doesn't wait it out, because SSE events and mutations invalidate, which refetches regardless. A load that promises a fresh copy (a form seeded from it) passes `staleTime: 0`. Queries retry only a request that got no API answer (network failure, timeout, gateway page) — an API error is the server's verdict and shows at once. A page keeps showing its last data when a refetch fails, so that failure gets a toast instead (`watchBackgroundRefetchErrors`, wired in the root layout): only for a query on screen with data, never for a failed «Показать ещё» (the feed shows its own error), a missing answer (the connection banner's) or session expiry; a query that should fail quietly, like a glanceable poll, sets `meta: { quietRefetchErrors: true }`. Paginated feeds use `createInfiniteQuery` with the generated `…InfiniteOptions` and keyset paging ([ADR-0023](adr/0023-keyset-cursor-pagination-for-feeds.md)): each response carries an opaque `nextCursor` (null on the last page) that `getNextPageParam` hands back as `cursor`, and `initialPageParam: {}` asks for the first page (hey-api reads an object page param as request overrides, a string as the cursor). A refetch recomputes every later page's cursor from the fresh page before it, so loaded pages never overlap and the feeds need no dedupe; "Показать ещё" is disabled while the query fetches at all (`isFetching`), since fetching the next page during a background refetch can overwrite it ([infinite queries](https://tanstack.com/query/latest/docs/framework/react/guides/infinite-queries)).

### 2. Loads guard, prefetch, and only sometimes wait

A `load` can guard the route, provide navbar data (`title`, `back`, `actions`), and start the page's fetch early. Public loads can prefetch as soon as the cache is restored. For example, `void queryClient.query(getScheduleOptions()).catch(() => {})` starts fetching on hover or tap when SvelteKit preloads the route. Set `visibleFor` on a navbar action to evaluate its visibility against the live user query. See the frontend guide for loads whose decisions require identity. [Access control](frontend/state.md#access-control-dont-duplicate-guards)

A load **awaits** a query when the page needs the result to render, such as the initial values for festival settings, a nomination title, or a staff card that maps a missing user to a 404. Use `queryForLoad(queryClient, options)` (`#lib/api`) for a single immediate attempt with a `TimeoutError` after `FIRST_PAINT_TIMEOUT_MS`. Use `throwApiError(apiError, fallback)` to turn a load failure into an error page.

### 3. Writes go through `createMutation`

A user-triggered write is a `createMutation` over the generated `…Mutation()` options, and the mutation's own `onSuccess` invalidates what it changed ([ADR-0022](adr/0022-createmutation-for-writes.md)):

```svelte
<script lang="ts">
	import { createMutation, useQueryClient } from '@tanstack/svelte-query';

	import {
		listSubscriptionsQueryKey,
		createSubscriptionMutation
	} from '#lib/api/generated/@tanstack/svelte-query.gen.js';

	const queryClient = useQueryClient();
	const subscribeMutation = createMutation(() => ({
		...createSubscriptionMutation(),
		onSuccess: () => queryClient.invalidateQueries({ queryKey: listSubscriptionsQueryKey() })
	}));

	function handleSubmit() {
		formError = '';
		subscribeMutation.mutate(
			{ body: { eventId: event.id, leadMinutes } },
			{
				onSuccess: () => toastService.add('Подписка оформлена', 'success'),
				onError: (error) => {
					formError = getApiErrorDetail(error) ?? 'Не удалось оформить подписку';
				}
			}
		);
	}
</script>

<Button onclick={handleSubmit} disabled={subscribeMutation.isPending}>Подписаться</Button>
```

- **Writes are online-only by default.** The root client sets `networkMode: 'always'`. Gate those controls with `offlineWriteGate` or `offlineUnavailable`. Only subscriptions, unsubscriptions, quest awards and feedback opt into TanStack's `online` mode and [offline replay](offline/writes.md#write-queue).
- **Queued writes send `X-Expected-User-Id`.** The session cookie authenticates the request. The optional header restricts it to the account that queued it. The web identity provider rejects a different signed-in user with 403.
- **Feedback retries reuse one UUIDv7.** Send the same `feedbackId` and text on each attempt. The same author gets the original ID and 201. A different author or text gets 409 (`FEEDBACK_ALREADY_EXISTS`). Older requests without an ID still work, but the server assigns a new ID on each attempt. Deploy the API before the frontend because older servers reject unknown fields.
- **Invalidation goes on the mutation; UI work goes on the call.** `createMutation`'s callbacks run even after the component unmounts. `mutate(vars, { onSuccess, onError })` callbacks are skipped once it has unmounted ([Mutations](https://tanstack.com/query/latest/docs/framework/react/guides/mutations)), so toasts, closing a dialog and form errors go there. A toast that must survive the refetch removing its own component goes on the mutation instead (`UserVoteNotice`, `ScheduleChangeCard`).
- **Return the invalidation** so `isPending` lasts until the fresh data arrives ([TkDodo](https://tkdodo.eu/blog/mastering-mutations-in-react-query)). Use `void` when the refetch would change the open dialog's own content (`ChangePasswordModal`, `ChangeEmailModal`), or when it is heavy and the user doesn't need it first (schedule edits).
- **`isPending` is the busy flag.** Disable the trigger with it, so a double-tap can't send twice.
- **`mutate` by default.** Use `mutateAsync` in `try/catch` only when the caller needs a promise: a browser-API sequence (push subscribe), a child that awaits the action (`SocialConnectionRow`), or calls that can overlap (sync sources). `mutate` only runs the callbacks of its latest call.
- **Forms keep their own `formError`**, set in `onError` and cleared on input, because they mix client-side and API errors. Don't derive it from `mutation.error`. If you do call `mutation.reset()` from an `$effect`, wrap it in `untrack`: reading any field of a mutation result makes the effect depend on all of them.
- **Errors are thrown by the SDK.** Generated mutations and queries use `throwOnError: true`. Both `onError` and `query.error` receive a coded problem, an uncoded `HttpFailure` or a transport exception. Branch on `getApiErrorCode(error)` for application failures.

A plain SDK call (`await sdkCall()`, then check `error`) remains only where no component submits anything: the offline-logout flush, notifications read-on-view, and the `currentUserOptions` query function.

> Query params go under `query`, path params under `path`, and the request body under `body` — flat on the options object, not nested under `params`.

## TypeScript Types

hey-api generates a **named export per schema** into `types.gen.ts` (re-exported from `#lib/api/generated`). Import the type you need directly — do not re-alias it locally. Backend request and response records follow ASP.NET naming (`*Request`, `*Response`, e.g. `NotificationResponse`).

```typescript
import type { NotificationResponse } from "#lib/api/generated/index.js";
```

Request bodies, query params, and responses are named too — `UpdateSettingsData['body']`, `ListUserNotificationsData['query']`, `GetVotingNominationResponse` — so reach for those instead of hand-walking a `paths[...]` tree. **Do not** reintroduce the old pass-through aliases (`type X = components['schemas']['X']`): with named exports they are pure indirection, and the generated name is the single source of truth. A genuine app-composite type (e.g. `ScheduleEventWithSubscription` in `#lib/types/`) is fine — it _adds_ structure over a generated type, it doesn't just rename one.

### Enum schemas are the single source of truth

Backend C# enums serialized via `JsonStringEnumConverter` (`UserRole`, `Permission`) are emitted as OpenAPI enum schemas, so `frontend-generate-api` regenerates them as string-literal unions. Never hand-copy enum values on the frontend — import the generated union. Permission literals in `lib/utils/permissions.ts` type their constants as the generated `Permission`, so a backend rename/removal makes the stale literal fail `pnpm check` instead of silently breaking permission checks (same drift-guard idea as the error `code` union below). To expose a new enum on the wire, type a DTO field with the enum and run `just frontend-generate-api`.

### Field conventions

- **Keep the order returned by the server.** Internal sort keys stay private so the server can change them independently.
- **A number with a unit names it**: `durationSeconds`, `leadMinutes` on the wire (camelCase, ASP.NET Core default). Timestamps use `DateTimeOffset` with explicit UTC offsets.
- **A `PATCH` body is a JSON Merge Patch** ([RFC 7396](https://www.rfc-editor.org/rfc/rfc7396.html)): a missing field is left alone and `null` clears the value. A field that can't be cleared refuses `null` with a 400, so its type is `x?: T`, never `x?: T | null`. On the backend that is `PatchField<T>` (omitted vs provided). A write that replaces a whole value (the voting window) is a `PUT`.
- **Name a single selected row once.** The schedule returns `currentEventId`. The client derives each row’s flag in `mergeSubscriptions`.

### Where we differ from the Zalando guidelines

The API follows the [Zalando RESTful API guidelines](https://opensource.zalando.com/restful-api-guidelines/) except where a rule fights ASP.NET Core defaults, the generated client, or this app's single first-party consumer:

- **Enum values are lowercase** (rule 240 asks for UPPER_SNAKE), and **enums are closed** (rule 112 asks for `examples`): the closed unions feed the `code`, `Permission` and `SseEventName` drift guards.
- **Validation errors are 400** (`HttpValidationProblemDetails`, ASP.NET Core `AddValidation()` default), with `errors` keyed by camelCase field name.
- **Pages are `{<items>, nextCursor}`** (rule 248 asks for `items`, `next` links), per ADR-0023; the staff directories keep a `total` (rule 254).
- **Durations are integers with a unit suffix** (rule 127 asks for ISO 8601).
- **Unknown input fields and non-strict numbers are refused** (`JsonUnmappedMemberHandling.Disallow` and `JsonNumberHandling.Strict` on `HttpJsonOptions`), as rule 109 asks.
- **A few routes are actions** (rules 138, 141): auth, the notification read markers, imports, draws, cancels and the push lookups, which keep a bearer capability out of the URL.

## Mutations & Data Recovery

- **UI Consistency**: after a successful mutation, invalidate the queries it changed — `queryClient.invalidateQueries({ queryKey: listSubscriptionsQueryKey() })` — so what is on screen refetches and the rest refetches when next shown. Keys match by prefix, so a list key covers its infinite variant too. Optimistic writes follow TanStack's order: `cancelQueries`, `setQueryData`, then `invalidateQueries` (mark-all-read zeroing the badge). A local optimistic value can key off the mutation itself instead (a vote counts `+1` while `isPending` and the refetched row doesn't carry it yet).
- **No SvelteKit invalidation**: loads hold no data, so nothing calls `depends`/`invalidate`/`invalidateAll`/`refreshAll` — the last two would also re-run the root load and replace the cache.
- **Return Checking** (plain SDK calls only): success payload, error payload, and response metadata come back on the SDK return (`data`, `error`, `response`). `response` is optional (`response?.ok`, `response?.status`) — a network failure yields `error` with no `response`.
- **A plain SDK call never throws** (`throwOnError` is off on the client): every failure, a dropped connection included, comes back as `error`. So don't wrap one in `try/catch` to handle API failures; that `catch` can't fire for them. The generated query and mutation options are the opposite: they pass `throwOnError: true`, so failures arrive as `query.error` / `onError` (or a rejected `mutateAsync`).

### Client-generated IDs for creates without a natural key

A lost response followed by a second press must not create the row twice. Where a natural key already turns a repeat into a 409 (one vote per nomination, one subscription per event), the server keeps generating the ID. Where nothing would catch the repeat and a duplicate does harm (`POST /notifications/broadcasts` sends to everyone again; `POST /ticket-batches` makes a second batch whose barcodes the organizer never saw), the **client** sends the ID ([ADR-0034](adr/0034-client-generated-ids-for-unkeyed-creates.md)):

- **Generate a UUIDv7 with `import { v7 as uuidv7 } from "uuid"`** when the form opens. The server rejects any other version with a 400.
- **Keep it across submits; draw a new one only once the intent is settled**: on success, or on the endpoint's "already exists" 409.
- **The server replays an identical request.** Same caller and payload → the existing resource and the original success status; the side effect does not run again. A different payload under a taken ID → 409.

A `PATCH` that sets a state needs no ID: requesting the state that already holds is a 204 that writes and announces nothing (the schedule edits: set current, skip, move).

### Long-running actions (202 Accepted)

Both sync sources require `sync:run` for reads and writes. See
[sync run history](backend/persistence.md#sync-run-history) for stored results.

- Send `POST /sync/{source}?requestId={uuid}` with a fresh UUIDv7 per user action.
  Keep the ID if the response gets lost. Repeating the same ID for the same
  organizer and source returns the original run, even after completion.
  Older clients can omit the ID and the server supplies one.
- Expect 202 with the run, `Location: /api/sync/runs/{id}` and `Retry-After: 5`.
  Poll `GET /sync/runs/{id}` while active. Back off to 30 seconds. Stop on
  completion and refresh the source list. This follows the
  [asynchronous request-reply pattern](https://learn.microsoft.com/en-us/azure/architecture/patterns/asynchronous-request-reply).
- `GET /sync/sources` returns availability, the latest run, last successful
  completion and up to ten recent runs per source, newest first. The root
  layout invalidates the list on `sync_run_updated`. The signal carries no
  private data. A reconnect also refreshes active status.
- A different request for a busy source returns 409 with `SYNC_ALREADY_RUNNING`
  and the active `runId` when available. `SYNC_REQUEST_CONFLICT` means the ID
  belongs to another action. `SYNC_UNAVAILABLE` means the source needs setup.
  A deliberate retry after a failed run starts a new run with a fresh ID.

## Inbound webhooks

Webhook routes are server-to-server. Keep TicketsCloud path secrets out of logs.
See the [FestEngine operator guide](festengine-operator.md) for signed deliveries.

## Russian Localization & Error Handling

For `INTERNAL_ERROR`, `throwApiError` and `queryView` pass the optional `requestId` to `ErrorState` as `errorId`. The user can quote this reference to support. Keep the screen-specific fallback message when the server omits the reference.

The SDK error interceptor keeps coded problem bodies intact. Other HTTP failures become `HttpFailure` with the response status and no raw text. Only connection failures and uncoded 502/503/504 responses qualify for offline retries. A permanent rejection such as an HTML 413 ends the queued write even if the body read times out or the connection drops after the headers arrive.

Give a failure a new public code when the client needs distinct wording, behavior or recovery. Keep unexpected implementation failures behind `INTERNAL_ERROR`. Older cached clients use the calling screen's fallback for unknown codes.

Russian copy is mandatory (AGENTS.md, "Never"). API-specific rule: normalize failures before presenting them — never expose raw backend stack traces or internal identifiers, and show a friendly Russian message explaining how to recover or retry.

- **Error shape**: every error response is [RFC 9457](https://www.rfc-editor.org/rfc/rfc9457.html) problem details, `application/problem+json` ([ADR-0044](adr/0044-errors-as-rfc-9457-problem-details.md)): `type`, `title`, `status`, our `code` extension, and problem-specific members (`retryAfter`, `reason`, `errors`, `requestId`, …) beside them at the top level (`ProblemDetails`). Map failures by the machine-readable `code`, not by HTTP status, `type` or `title`.
- **Single funnel**: `getApiErrorDetail(error)` (`lib/api/errors.ts`) turns the SDK's `error` into Russian copy — the mapped `code`, or the connection message when the request got no answer (a `TypeError` the network produced, from `fetch` itself or from reading the body after the connection dropped — the client's `fetch` is wrapped to record those, so a `TypeError` from our own code isn't mistaken for one — or a `TimeoutError` from `timeoutSignal`; `isConnectionFailure` exposes that test). Never branch on `response.status` to pick copy. For **inline form errors** use `getApiErrorDetail(error) ?? '<fallback>'`, and first `getApiFieldError(error, '<field>')` for each field that has its own error slot, so a `VALIDATION_ERROR` lands under its input; for **mutations/toasts** use `toastService.error(error, '<fallback>')`; for a **failed query** a page renders `ErrorState` inline with `{ status: 500, message: getApiErrorDetail(query.error) ?? '<fallback>' }`; for a **`load` that awaits a query** use `throwApiError(apiError, fallback)` from the same module — it throws a SvelteKit `error()` with the mapped copy (and carries `code` on `App.Error`), so a load failure looks like every other error instead of a bespoke per-page string. A query rethrows the problem _body_, without the HTTP response, so `throwApiError` takes the page's status from the body's `status` member (the HTTP status for an uncoded response, or 500 without a response): a missing record is a 404 page. A load that wants page-specific copy for a "not found" still checks `getApiErrorCode(error)` (`USER_NOT_FOUND`, `NOMINATION_NOT_FOUND`) and throws its own `error(404, …)`. Add new copy to the `ERROR_MESSAGES` dictionary there. (Permission guards and offline-cache-miss states still throw `error()` directly — they have no API `code` to map.)
- **`code` is a typed union**: the backend stamps the closed set of client-facing codes onto `ProblemDetails.code` as an OpenAPI enum, so `frontend-generate-api` regenerates it as a string-literal union. Dictionary keys are checked against it — a typo is a compile error.
- **A distinct failure gets its own `code`, not a sub-reason.** The voting refusals are `VOTING_TICKET_REQUIRED` and `VOTING_DISABLED` (both 403), not `ACCESS_DENIED` plus a `reason`, so the code enum and its drift guard cover them ([AIP-193](https://google.aip.dev/193): one machine-readable reason per failure). Where a code's extension members do steer the copy, the route documents them with a typed model — `InvalidScheduleFileProblem` on the schedule import — so hey-api emits the `InvalidScheduleFileReason` union and `SCHEDULE_FILE_MESSAGES` in `errors.ts` is checked against it with `satisfies Record<…>`; a backend unit test keeps that model and the exception's members in step.
- **Client forms validate constraints locally; server `VALIDATION_ERROR` identifies the rejected field.** `HttpValidationProblemDetails.errors` keys identify which field failed so `getApiFieldError` can highlight it with Russian copy without exposing English DataAnnotations strings.
- **Drift guard**: a compile-time exhaustiveness check in `errors.ts` fails `pnpm check` if the backend adds a client-facing code that is neither given copy nor listed in `GENERIC_FALLBACK_CODES`. After changing backend error codes, run `just frontend-generate-api` and resolve any new code the guard reports.
