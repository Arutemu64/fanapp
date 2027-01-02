# API Integration Guide

How the Vue frontend uses [`@hey-api/openapi-ts`](https://heyapi.dev/) to call the ASP.NET Core backend with typed requests, and [TanStack Query](https://tanstack.com/query/latest/docs/framework/vue/overview) to cache what it reads. The frontend is a client-rendered SPA, so the browser talks to the backend directly.

The generator (config in `frontend/openapi-ts.config.ts`) emits, into `frontend/src/lib/api/generated/`, a typed **SDK** (one function per operation, in `sdk.gen.ts`), the **types** (`types.gen.ts`), a bundled **fetch client** (`client/`), and, from the [`@tanstack/vue-query` plugin](https://heyapi.dev/openapi-ts/plugins/tanstack-query), the **query options and keys** for every operation (`@tanstack/vue-query.gen.ts`: `getScheduleOptions()`, `getScheduleQueryKey()`, `listFeedbackInfiniteOptions()`, …). Each operation function returns `{ data, error, request?, response? }`. `data`/`error` are narrowed by the `error` discriminant; `request`/`response` are optional because a network failure produces no response. Output is run through Prettier by the generator (`output.postProcess`), so it stays formatted and is checked by the format gate like any other source.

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

[clientConfig.ts](../frontend/src/lib/api/clientConfig.ts) configures the generated SDK for cookie-authenticated requests to `/api`. Import the transport interceptors once in [main.ts](../frontend/src/main.ts). Each app creates its own QueryClient, restores [saved data](offline/persistence.md) and installs VueQueryPlugin before the router starts.

Use the generated options with `useQuery` and `useMutation`. Pass a getter (`useQuery(() => options)`) when keys or `enabled` state depend on props, route parameters or identity. Components use these TanStack Query helpers rather than importing raw SDK operations directly. Keep [access control](frontend/state.md#access-control-dont-duplicate-guards) in the router. Share the same options between screens and offline warm-up.

```ts
import { useQuery } from '@tanstack/vue-query';
import { getScheduleOptions } from '#lib/api/generated/@tanstack/vue-query.gen.js';

const schedule = useQuery(getScheduleOptions());
```

Use `useQueryView` and `QueryState` for first load, offline misses, stale results and errors. The query cache reports unexpected failures to Sentry when configured. Background failures with visible cached content share a toast. Use `meta.quietRefetchErrors` when the screen reports its own refresh error.

Put invalidation on the mutation so it still runs if the component unmounts. Put local feedback, closing a dialog or clearing a form in the call to `mutate`. Register [queued writes](offline/writes.md) before restore. Use the generated query key factories for invalidation and avoid duplicating server records in Pinia.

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

For `INTERNAL_ERROR`, `queryView` passes the optional `requestId` to `QueryState` as `errorId`. The user can quote this reference to support. Keep the screen-specific fallback message when the server omits the reference.

The SDK error interceptor keeps coded problem bodies intact. Other HTTP failures become `HttpFailure` with the response status and no raw text. Only connection failures and uncoded 502/503/504 responses qualify for offline retries. A permanent rejection such as an HTML 413 ends the queued write even if the body read times out or the connection drops after the headers arrive.

Give a failure a new public code when the client needs distinct wording, behavior or recovery. Keep unexpected implementation failures behind `INTERNAL_ERROR`. Older cached clients use the calling screen's fallback for unknown codes.

Russian copy is mandatory (AGENTS.md, "Never"). API-specific rule: normalize failures before presenting them — never expose raw backend stack traces or internal identifiers, and show a friendly Russian message explaining how to recover or retry.

- **Error shape**: every error response is [RFC 9457](https://www.rfc-editor.org/rfc/rfc9457.html) problem details, `application/problem+json` ([ADR-0044](adr/0044-errors-as-rfc-9457-problem-details.md)): `type`, `title`, `status`, our `code` extension, and problem-specific members (`retryAfter`, `reason`, `errors`, `requestId`, …) beside them at the top level (`ProblemDetails`). Map failures by the machine-readable `code`, not by HTTP status, `type` or `title`.
- Use `getApiErrorDetail(error)` for Russian messages and `getApiFieldError` for input errors. Supply a feature-specific fallback when the error has no mapped message. Use `getApiErrorCode` for behavior tied to a public code.
- **`code` is a typed union**: the backend stamps the closed set of client-facing codes onto `ProblemDetails.code` as an OpenAPI enum, so `frontend-generate-api` regenerates it as a string-literal union. Dictionary keys are checked against it — a typo is a compile error.
- **A distinct failure gets its own `code`, not a sub-reason.** The voting refusals are `VOTING_TICKET_REQUIRED` and `VOTING_DISABLED` (both 403), not `ACCESS_DENIED` plus a `reason`, so the code enum and its drift guard cover them ([AIP-193](https://google.aip.dev/193): one machine-readable reason per failure). Where a code's extension members do steer the copy, the route documents them with a typed model — `InvalidScheduleFileProblem` on the schedule import — so hey-api emits the `InvalidScheduleFileReason` union and `SCHEDULE_FILE_MESSAGES` in `errors.ts` is checked against it with `satisfies Record<…>`; a backend unit test keeps that model and the exception's members in step.
- **Client forms validate constraints locally; server `VALIDATION_ERROR` identifies the rejected field.** `HttpValidationProblemDetails.errors` keys identify which field failed so `getApiFieldError` can highlight it with Russian copy without exposing English DataAnnotations strings.
- **Drift guard**: a compile-time exhaustiveness check in `errors.ts` fails `pnpm check` if the backend adds a client-facing code that is neither given copy nor listed in `GENERIC_FALLBACK_CODES`. After changing backend error codes, run `just frontend-generate-api` and resolve any new code the guard reports.
