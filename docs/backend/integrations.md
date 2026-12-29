# Vendor integrations

Configure [typed options](../../backend/CONFIGURATION.md) at deployment.
Test duplicate delivery, signature failures and retries with synthetic payloads.

## Tickets and TicketsCloud

[TicketEndpoints](../../backend/FanFan.Api/Features/Tickets/TicketEndpoints.cs) serves
self-service barcode linking (`POST /me/ticket`), ticket listing, idempotent
UUIDv7 batch generation (`POST /ticket-batches`), event-to-role mapping and the
secret-path TicketsCloud webhook (`POST /webhooks/tcloud/{token}`).

- Save each batch and its tickets in one [atomic EF Core save](https://learn.microsoft.com/en-us/ef/core/saving/transactions#default-transaction-behavior).
  A barcode collision retries the whole batch, up to five attempts. A repeated
  batch ID returns the stored barcodes in ordinal order only when the issuer,
  role and amount match. Otherwise the request returns `409`.
- `FAN-` barcodes fold lowercase and `I`/`L`/`O` confusables after trying an
  exact lookup. Linking locks the user and ticket rows so concurrent claims
  pick one winner. `GET /me` returns the linked ticket summary.
- The webhook compares SHA-256 hashes of the incoming and configured tokens
  with `FixedTimeEquals` and returns `404` on mismatch. Extra webhook JSON
  fields are ignored.

## Sync TicketsCloud and Cosplay2

[SyncEndpoints](../../backend/FanFan.Api/Features/Sync/SyncEndpoints.cs) and both cron
triggers commit a pending run and its Wolverine command together. See
[status and retry semantics](../api.md#long-running-actions-202-accepted).
Set `Scheduler__SyncTcloudCron` or `Scheduler__SyncCosplay2Cron` to enable
scheduled imports. Busy ticks skip that source. The CLI runs the same
executor directly and exits with code 1 if busy or failed.

### Sync recovery

A partial unique index admits one unfinished run per source. A PostgreSQL
advisory lock serializes execution per source across replicas and CLI runs.
The [command handler](../../backend/FanFan.Api/Features/Sync/SyncJobs.cs) allows 30 minutes
per attempt. Cancellation and transient PostgreSQL errors can retry the same
ID. Vendor clients handle HTTP retries. Check the run result for vendor and
validation failures. TicketsCloud persists counts with each committed batch.
Cosplay2 applies the full snapshot in one transaction.

A dead letter closes the matching unfinished run unless another worker owns
it. Every five minutes the recovery job checks unlocked sources. After 30
minutes without an update it fails an abandoned running row or reissues a
pending command with the original ID. A late delivery cannot reopen a closed
run. The status row remains authoritative if live notification fails.
See the [jobs review](../research/background-jobs.md) for the failure cases behind these rules.

## FestEngine

`POST /webhooks/festengine` uses `StandardWebhooks.StandardWebhooks` to verify
the original UTF-8 body and the integer-second timestamp against UTC (±300 s).
A missing or invalid `FestEngine:WebhookSecret` or failed verification returns 404.
FanFan separately drops `row.show` and `row.play` cues older than 60 s
and records stage actions through `ScheduleEditor` with origin `fest_engine`.
Managers with `settings:manage` can pause these edits in festival settings
(`PATCH /settings` with `{"festEngineEnabled":false}`). While paused,
actionable signed events return 403. Re-enable with `true`. The webhook
secret is required in either case.

See the [operator guide](../festengine-operator.md) for stage cues and troubleshooting.
