# FAN FAN background jobs review

Reviewed on 27 December 2026 at `65b54c21` with .NET 11, PostgreSQL 19 and
[Wolverine 7.2.0](../../backend/Directory.Packages.props). This is a recommendation
for [proposed ADR-0060](../adr/0060-dotnet-jobs.md). The findings describe
the original implementation. See [sync recovery](../../backend/README.md#sync-recovery)
and the [HTTP contract](../api.md#long-running-actions-202-accepted) for the
subsequent changes.

**Keep Wolverine in the API. Fix sync recovery first.** A scheduler alone would
be excessive for two daily deletes. FAN FAN also needs to commit user actions
and durable work together, recover across restarts and coordinate several API
replicas. [Schedule edits](../../backend/FanFan.Api/Features/Schedule/ScheduleEditor.cs),
[settings](../../backend/FanFan.Api/Features/Settings/SettingsService.cs),
[notification fan-out](../../backend/FanFan.Api/Features/Notifications/NotificationFanOut.cs)
and [manual sync](../../backend/FanFan.Api/Features/Sync/SyncService.cs) already
share the [EF outbox](https://wolverinefx.net/guide/durability/efcore/outbox-and-inbox.html).
The [existing integration test](../../backend/FanFan.Tests/Jobs/BackgroundJobTests.cs)
checks rollback, restart, delayed retry and deduplication.

## What breaks today

I used the repository's PostgreSQL fixture and fake TicketsCloud client in an
isolated Release build. Seven temporary probes reproduced the following outcomes.
The probes assert the observed behavior, including bugs. They measure neither
production frequency nor vendor performance. Cosplay2 uses the same tracker
and handler pattern. The failure injections used TicketsCloud.

1. **A manual request can disappear or stay busy indefinitely.**
   [The tracker](../../backend/FanFan.Api/Features/Sync/SyncRunTracker.cs)
   reaps every unfinished row older than 30 minutes by creation time before
   claiming the requested ID. Delivering a 31-minute-old pending request marked
   it failed without ever starting. In a separate HTTP test I held the source
   lock until Wolverine dead-lettered the command. After release the status API
   still returned `pending`. [The abandonment hook](../../backend/FanFan.Api/Jobs/BackgroundJobs.cs)
   handles mailings only. Recovery runs on another request or start, never on a
   status read. With cron off, the [disabled button](<../../frontend/src/routes/(app)/(protected)/tools/components/SyncSourceCard.svelte>)
   can prevent the very action that would recover the source.

   Separate queue age from abandoned execution. Let a delayed command claim
   its own pending row. If queued work expires by policy, show that explicitly.
   On final failure, close only the matching unfinished run under the source
   guard. Periodically reconcile abandoned runs even without another trigger.
   Check lock ownership and delivery state before declaring work lost. Alert
   on old pending work while a valid command still exists.

2. **Timeout recovery depends on the trigger.** The installed
   [default execution timeout is 60 seconds](https://github.com/JasperFx/wolverine/blob/cd50f1345ac16ee81ce21c371aa63d2d56ce1c90/src/Wolverine/WolverineOptions.cs#L701).
   In the HTTP test a stalled first attempt was cancelled around that deadline.
   The second attempt finished the same run. In a separate test I cancelled
   [a scheduled handler](../../backend/FanFan.Api/Features/Sync/SyncJobs.cs)
   during the vendor call and directly invoked it again. It returned normally
   without another vendor attempt. The old run remained `running`. The trigger
   passes a null ID, so the unique index rejects the new run.

   Have cron admit a run and enqueue the same ID-bearing command as HTTP.
   Deduplicate redelivery of the same scheduled occurrence. Keep busy ticks
   skippable. Measure whole-import durations, then set a bounded
   [per-handler timeout](https://wolverinefx.net/guide/handlers/timeout) or
   checkpoint work that routinely exceeds it. Include notification batches
   in this measurement. Their local send budget is 90 seconds and the parent
   token can cancel sooner.

3. **A successful import can be reported as failed.** I injected an exception
   at the second `pg_notify` call. The ticket existed and the run had a
   success result, a failure message and status `failed`.
   [SyncExecutor](../../backend/FanFan.Api/Features/Sync/SyncExecutor.cs)
   catches errors from both import and completion. The tracker writes the
   terminal state before signaling and allows a second terminal write.

   Guard terminal updates by run ID and current state. Treat a failed
   [PostgreSQL signal](https://www.postgresql.org/docs/current/sql-notify.html)
   as a missed refresh. Log it and allow clients to refetch. Keep completion
   persistence errors separate from import failures.

4. **Job success and business success diverge.** A fake vendor threw after
   200 tickets. The [first batch](../../backend/FanFan.Api/Features/Tickets/TicketImportService.cs)
   remained committed, the run failed, and the scheduled handler returned
   normally. [Cosplay2](../../backend/FanFan.Api/Features/Voting/CosplayImportService.cs)
   instead applies its snapshot in one transaction. With the source lock held,
   the [CLI](../../backend/FanFan.Api/Cli/SyncCommands.cs) printed completion
   and exited zero without calling TicketsCloud.

   Replace the ambiguous Boolean with explicit finished, skipped and failed
   outcomes. Show partial progress when known. A vote conflict or missing
   credentials needs correction. Both vendor clients already use
   [.NET HTTP resilience](https://learn.microsoft.com/dotnet/core/resilience/http-resilience)
   in [registration](../../backend/FanFan.Api/Bootstrap/IntegrationsRegistration.cs).
   Reserve bounded whole-job retries for replay-safe transient failures.
   [Retries at multiple layers multiply load](https://aws.amazon.com/builders-library/timeouts-retries-and-backoff-with-jitter/).
   Only exceptions that escape reach Wolverine's 1, 2 and 4 second retry policy.
   Mark the run terminal after retry exhaustion, since a failed row rejects redelivery.

## What to simplify

Keep the [partial unique index](../../backend/FanFan.Api/Data/Configurations/SyncRunConfiguration.cs)
for admission and the advisory lock for execution. The index rejects a second
active row. It cannot stop two deliveries claiming the same row. The lock also
protects a healthy long-running import from reaping. A local
[sequential queue](https://wolverinefx.net/guide/messaging/transports/local.html)
covers neither other replicas nor CLI runs. It serializes unrelated manual
vendors on one node. Remove that restriction after testing simultaneous imports
if no shared capacity limit requires it. Share the run lifecycle across both
importers. Keep their transaction and conflict rules separate.

- **Cleanup** already uses repeatable set-based deletes for
  [30-day notification retention](../../backend/FanFan.Api/Features/Notifications/PurgeNotificationsHandler.cs)
  and [expired auth state](../../backend/FanFan.Api/Features/Auth/RemoveExpiredCodesHandler.cs).
  [Defaults](../../backend/FanFan.Api/appsettings.json) are 04:20 and 04:30
  in the configured time zone. Vendor schedules are opt-in. Track last success,
  duration and deleted counts. One successful sweep can catch up after downtime.
  Avoid a status table per cleanup task.
- **Delivery** needs [per-destination leases and outcomes](../../backend/FanFan.Api/Features/Notifications/DeliveryWorker.cs).
  A provider may accept a send before a worker crashes. Keep the per-minute
  scan of overdue rows. It tolerates a missed [recurring tick](https://wolverinefx.net/guide/messaging/recurring.html).
  Follow the [delivery review](notification-delivery.md) for ambiguous sends.
- **Live events** use a [listener per replica](../../backend/FanFan.Api/Features/Realtime/LiveEvents.cs).
  Keep that hosted service. The [TicketsCloud webhook](../../backend/FanFan.Api/Features/Tickets/TicketEndpoints.cs)
  imports one order inline. If acknowledgement latency becomes a problem,
  persist an authenticated order reference for processing before acknowledging.

## How organizers should start work

1. Keep the existing TicketsCloud and Cosplay2 actions. Authorize
   [POST /sync/{source}](../../backend/FanFan.Api/Features/Sync/SyncEndpoints.cs)
   with `sync:run`, allowlist sources and reject unconfigured ones before enqueue.
   Derive the actor from the session. Keep cleanup, queue names, schedules and
   serialized commands out of the public interface.
2. Commit the pending run and command together. Reuse a client-generated request
   ID on reconnect or lost response, scoped to actor and action. Return the
   original run for a retry, even after it finishes. For a different request
   against a busy source, keep 409 and point to the active run. FAN FAN already
   uses a [similar retry rule for feedback](../api.md).
3. Return 202 after commit with the run ID, `Location: /api/sync/runs/{id}`
   and `Retry-After`. Add that permission-checked GET. Today's location lists
   only the latest run per source and a newer run can hide the result.
   Keep the list for overview. Follow Microsoft's
   [asynchronous request-reply guidance](https://learn.microsoft.com/en-us/azure/architecture/patterns/asynchronous-request-reply).
4. Treat [SSE](../../frontend/src/routes/+layout.svelte) as a refresh hint.
   Refetch on reconnect and poll with backoff only while a visible run is
   active. Show queue time, start, duration, trigger, last success, result and
   safe error detail in Russian. Show recent runs on demand. A deliberate retry
   starts a new audited run. Never replay a raw queue message from this screen.

## Runner options and operator access

- **Stay with Wolverine.** Reuse one store and retry system. The cost is its
  schema, code generation and operational knowledge. Split workers out of the
  API only if measured resource contention or independent scaling warrants it.
  See [Microsoft's background job guidance](https://learn.microsoft.com/en-us/azure/architecture/best-practices/background-jobs).
- **Hosted services** suit local listeners and disposable work. A bounded
  [in-memory channel](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/host/hosted-services?view=aspnetcore-11.0)
  provides backpressure but loses queued items on restart. Replacing Wolverine
  this way would require building persistence and recovery.
- **Quartz.NET** is worth considering for complex calendars and misfire rules.
  [AdoJobStore can enlist in an EF transaction](https://www.quartz-scheduler.net/docs/3.x/tutorial/job-stores/).
  That solves atomic scheduling. Existing message delivery would still need
  migration or a second system.
- **Hangfire** is attractive for dashboard-led operations. It needs a
  [PostgreSQL provider](https://github.com/HangfireIO/Hangfire.PostgreSql).
  Prove rollback, process-loss recovery and deduplication with that provider
  before switching. Its [dashboard](https://docs.hangfire.io/en/latest/configuration/using-dashboard.html)
  exposes serialized arguments and powerful controls.

For maintainers, pilot **read-only CritterWatch** privately in staging.
Check [schedules](https://critterwatch.jasperfx.net/ui/schedule-explorer)
and [dead letters](https://critterwatch.jasperfx.net/ui/dead-letters).
[Monitoring is free and administrative actions require a license](https://critterwatch.jasperfx.net/deployment/licensing).
Verify access control and payload redaction with synthetic messages before
production. [Broadcast commands](../../backend/FanFan.Api/Features/Notifications/NotificationMessages.cs)
include message bodies. Require separate privileges and an audit trail for
replay. Wolverine's [storage CLI](https://wolverinefx.net/tutorials/dead-letter-queues)
is outside the [current command dispatch](../../backend/FanFan.Api/Program.cs).

Alert on new dead letters before their seven-day expiry, overdue cleanup,
age of the oldest due delivery, and time since each enabled vendor's last
successful import. Track run failures separately from queue failures. A green
scheduler can coexist with a failed import. Check these signals before paying
for controls or building a general jobs console.
