# Background jobs and live events

[ADR-0060](../adr/0060-dotnet-jobs.md) explains why Wolverine runs in the API.
Keep message namespaces stable so workers can read persisted messages.
Stage commands before the final EF save, commit the transaction, then
flush the outbox. [Regenerate handlers](../testing/backend.md#regenerate-wolverine-handlers)
when a handler changes.

`Program.cs` registers the worker and one PostgreSQL listener per API process.
Allow Wolverine to initialize its own `jobs` schema in the application database.
The worker removes expired auth state and old notifications daily. It retries
unhandled exceptions after 1, 2 and 4 seconds before moving the message to
dead-letter storage. Handled business failures appear in the run history.
See [sync recovery](integrations.md#sync-recovery) for abandoned imports.

## Live updates

`SettingsService` saves a public configuration change and its message in the
same transaction. It flushes messages after commit. The handler publishes
`config_updated` on `fanfan_live`. The frontend refetches the current state,
so repeated or delayed signals are safe. Changes to private settings stay silent.

Run `curl -N http://127.0.0.1:8000/events` to see the handshake and 15-second
heartbeats. Update a public setting from an organizer session to see a live
event. [LiveEvents](../../backend/FanFan.Api/Features/Realtime/LiveEvents.cs) listens for
public signals and notification batch IDs from PostgreSQL.
[NotificationBatchDispatcher](../../backend/FanFan.Api/Features/Realtime/NotificationBatchDispatcher.cs)
reads inbox rows by batch ID and routes notifications by their stored owner.
A user with no external channels still receives this event. A recall sends
`notifications_updated` without any message or recipient data. Clients refetch
the signed-in user's feed and unread count.
[LiveEventStreams](../../backend/FanFan.Api/Features/Realtime/LiveEventStreams.cs) checks sessions
before sending private events.

If a client's queue fills, its stream closes without draining buffered events.
Listener loss, batch queue overflow or a failed batch read closes all streams.
The frontend refreshes its queries on reconnect. Each reset advances a generation
number so queued batches and late query results cannot reach new streams.

For cached public responses, follow the [invalidation order](../backend.md#invalidate-public-caches-after-a-write).

## Notification delivery

[NotificationFanOut](../../backend/FanFan.Api/Features/Notifications/NotificationFanOut.cs)
commits a mailing in one transaction. It groups inserts by 500 and stages
work for linked, enabled messengers and registered push devices. A finished
mailing counts inbox items. Provider acceptance and read status are separate.

Schedule alerts expire ten minutes after the source change. A delayed start
must still match the current act during planning and external delivery.
Stage snapshots replace earlier stage snapshots. Subscription updates replace
earlier updates for the same act. Editor notices and broadcasts stay separate.

[DeliveryWorker](../../backend/FanFan.Api/Features/Notifications/DeliveryWorker.cs) retries
explicit throttling and transient rejections. An unknown outcome, including
an expired sending lease, ends attempts for Telegram and Web Push. VK can retry
with the same `random_id`. This favors avoiding duplicate alerts at the cost of
occasionally missing an external send. The inbox copy remains available.

See [schedule changes and recall](schedule.md) and the [delivery measurements](../research/notification-delivery.md).
