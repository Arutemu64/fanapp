# Fanapp notification delivery review

Reviewed on 2026-12-26 at `64a9100a`. This review describes the original behavior. See the [backend guide](../../backend/README.md#background-jobs-and-live-events) for the implemented changes.

Keep the in-app inbox, transactional jobs and per-destination delivery records.
Simplify the rules that decide which messages still matter and which destinations
need work. An attendee should be able to read an announcement without enabling
any external channel. Each external alert should have a clear deadline, a reason
to replace an earlier alert, and a policy for an uncertain result.

## Implementation check

I ran a broadcast and a stage update concurrently for 1,500 visitors on
PostgreSQL with fake providers. Each message had 150 eligible Telegram
recipients, 100 VK recipients and 50 push subscriptions. Both versions
created 3,000 inbox items and completed 600 external sends. The original
created 6,100 delivery rows and skipped 5,500. Filtering destinations before
insertion reduced that to 600 rows. The savings depend on how many visitors
enable each channel.

## Findings in priority order

Five temporary tests in an isolated copy used the PostgreSQL fixture and fake
providers. They reproduced the following behavior. They measured neither
production throughput nor what a physical device displayed.

1. **A delayed job can name two current acts.** With act B on stage, handling
   act A's four-minute-old start put both A's start and B's current-stage
   announcement in the same attendee's inbox. The [subscription planner](../../backend/FanFan.Api/Features/Notifications/ScheduleChangeNotifications.Planning.cs)
   trusts the original change while the [global announcement](../../backend/FanFan.Api/Features/Notifications/ScheduleChangeNotifications.cs)
   uses the latest programme. In a separate test a nine-minute-old change got
   another ten minutes at [insertion](../../backend/FanFan.Api/Features/Notifications/NotificationFanOut.cs).
   Derive expiry once from the change time. Check that the act is still current
   before creating and sending a start alert. Keep historical editor notices
   separate from claims about what is on stage.
2. **Unrelated alerts replace each other.** A later editor notice suppressed
   a pending stage announcement in [ChannelSender](../../backend/FanFan.Api/Features/Notifications/ChannelSender.cs).
   Both use `ScheduleChange`. Two independent broadcasts also left
   [PushSender](../../backend/FanFan.Api/Features/Notifications/PushSender.cs)
   with the same `broadcast` topic. This can replace an outstanding push
   under [RFC 8030 §5.4](https://www.rfc-editor.org/rfc/rfc8030.html#section-5.4).
   The same value becomes the [display tag](https://notifications.spec.whatwg.org/#using-the-tag-member-for-a-single-instance).
   Use one explicit replacement rule across the database, push topic and
   display tag. Only stage snapshots replace other stage snapshots. Scope
   subscription updates to their act. Use independent IDs for broadcasts
   and editor notices. Order updates by source change, including delayed jobs.
3. **A lost reply can duplicate a Telegram alert.** The fake accepted a send
   and threw a timeout. [DeliveryWorker](../../backend/FanFan.Api/Features/Notifications/DeliveryWorker.cs)
   recorded `Ambiguous` with a retry time. Making the retry due produced a
   second send and a final `Accepted` row. Apply the same decision to
   expired sending leases. For routine alerts I would keep the inbox item
   and stop on unknown acceptance unless the provider can deduplicate.
   This trades a possible missed external alert for fewer duplicates.
4. **An inbox-only user still consumed two attempts.** One notification
   produced Telegram and VK rows, each claimed once and marked skipped.
   This follows from [fan-out](../../backend/FanFan.Api/Features/Notifications/NotificationFanOut.cs)
   creating both rows unconditionally. Simply filtering them out breaks
   [live updates](../../backend/FanFan.Api/Features/Realtime/NotificationBatchDispatcher.cs),
   which discover inbox items via those rows.

## A smaller implementation

- Keep the existing broadcast replay key, role selection and single mailing
  transaction from [ADR-0053](../adr/0053-transactional-postgres-jobs.md).
  The 500-row groups bound SQL statements. The transaction spans every group,
  so a cancellation can wait for the full commit. Keep this atomic unless
  measurements show unacceptable lock waits.
- First give each inbox row its batch ID. Read live batches directly from
  the inbox. [PostgreSQL NOTIFY](https://www.postgresql.org/docs/current/sql-notify.html)
  signals committed changes. Keep reconnect refetches. Test that an inbox-only
  user receives one private event with zero delivery rows. Then stage only
  enabled, linked messengers and registered devices. Recheck ownership,
  preferences, cancellation and expiry before sending. This assumes enabling
  a channel applies to future notifications.
- Keep [Wolverine's transactional outbox](https://wolverinefx.net/guide/durability/efcore/outbox-and-inbox.html)
  for reliable handoff. Let the delivery row own provider attempts and the
  next due time. Batch commands wake workers, and the [minute sweep](../../backend/FanFan.Api/Jobs/BackgroundJobs.cs)
  recovers due work. A short retry can wait until that sweep. Keep
  [SKIP LOCKED](https://www.postgresql.org/docs/current/sql-select.html#SQL-FOR-UPDATE-SHARE)
  and lease checks so concurrent workers can share work without holding a
  transaction during network calls.
- Use the same cancellation transition for broadcast recall and
  [schedule undo](../../backend/FanFan.Api/Features/Schedule/ScheduleEditor.cs).
  Undo currently defers the status change to a [later job](../../backend/FanFan.Api/Features/Schedule/ScheduleUpdatedHandler.cs).
  Mark the mailing cancelled in the undo transaction. Allow cleanup to run
  asynchronously. Hide cancelled items from feed and count reads immediately,
  and invalidate affected clients. In-flight sends can still finish.
- In [broadcast history](<../../frontend/src/routes/(app)/(protected)/tools/broadcast/components/BroadcastHistory.svelte>),
  refresh while a visible mailing is pending. The initial fetch can beat
  the worker. Describe `Finished` as publication to inboxes and the count as
  the audience size. [Web Push HTTP 201](https://www.rfc-editor.org/rfc/rfc8030.html#section-5)
  only confirms acceptance by the push service.

A smaller first release can fix freshness, replacement and retries with the
existing worker. The batch ID change needs a migration and a transition for
old batches. Keep existing rows readable while old jobs drain. Before replacing
the dispatch mechanism, measure time to first inbox update, oldest due delivery
by channel, skipped attempts, ambiguous outcomes and cancellation delay under
a representative broadcast alongside a stage change. A separate broker would
add another handoff without resolving any of the five reproduced cases.

## Make retries safe

- Give each publish action a stable key. Return the original announcement on
  replay. Reject reuse with different content or recipients, following
  [Stripe's idempotency example](https://docs.stripe.com/api/idempotent_requests).
- Commit each distinct inbox item together with its pending sends. A single
  change may produce several items for the same person. Enforce uniqueness per inbox item,
  channel and destination so each push subscription can receive a copy.
  A [transactional outbox](https://docs.aws.amazon.com/prescriptive-guidance/latest/cloud-design-patterns/transactional-outbox.html)
  survives a crash before dispatch, but a worker can still repeat a send.
- If a request times out after transmission or a worker dies before recording
  the response, record the outcome as unknown. [HTTP retry guidance](https://www.rfc-editor.org/rfc/rfc9110.html#section-9.2.2)
  supports automatic replay when the operation is idempotent or the first
  attempt provably had no effect. Otherwise, for routine announcements, rely
  on the inbox and accept a possible missed alert to avoid duplicates.

## Pace sends across workers

**Telegram.** The Bot API's [sendMessage](https://core.telegram.org/bots/api#sendmessage)
has no documented idempotency key. Share a free broadcast budget of about
30 messages per second per bot. Aim for one per second per chat and stay
within 20 per minute per group. Follow [Telegram's limits](https://core.telegram.org/bots/faq#my-bot-is-hitting-limits-how-do-i-avoid-this)
and wait at least [`retry_after` seconds](https://core.telegram.org/bots/api#responseparameters)
on flood control.

**VK.** Persist a distinct [`random_id`](https://github.com/VKCOM/vk-api-schema/blob/333481bd082ad747d4873ef4a77f9247097eeef0/messages/methods.json#L2247-L2265)
before each logical send and reuse it across attempts. The schema gives no
deduplication lifetime. Avoid assuming indefinite protection. Check
[VK errors](https://github.com/VKCOM/vk-api-schema/blob/master/errors.json)
6 and 29 for rate limits and 9 for flood control. Slow the affected sender.

**Web Push.** On [HTTP 429](https://www.rfc-editor.org/rfc/rfc8030.html#section-8.4),
pause sends to the affected resource. Parse [`Retry-After`](https://www.rfc-editor.org/rfc/rfc9110.html#section-10.2.3)
as seconds or an HTTP date. Retire [expired subscriptions](https://www.rfc-editor.org/rfc/rfc8030.html#section-7.3).

For all channels, bound retries of transient rejections with [exponential backoff and jitter](https://learn.microsoft.com/en-us/azure/architecture/best-practices/transient-faults).

## Stop obsolete sends

Set an absolute deadline, such as the start of a panel. Skip retries due at
or after it. Recalculate [push TTL](https://www.rfc-editor.org/rfc/rfc8030.html#section-5.2)
from remaining seconds on every attempt. Skip expired sends because zero TTL
still permits immediate delivery. A [Topic](https://www.rfc-editor.org/rfc/rfc8030.html#section-5.4)
replaces only pending updates on the same subscription.

Persist cancellation and check it before each batch. After any rate-limit
wait, atomically check cancellation and expiry when authorizing each send.
If cancellation wins, skip the send. If dispatch wins, the request may still
complete.
Report skipped, accepted and unknown counts separately. Refresh the inbox and unread
count when a cancellation removes items.
