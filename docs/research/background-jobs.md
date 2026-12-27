# Sync recovery findings

On 27 December 2026, temporary probes at `65b54c21` used PostgreSQL and a
fake TicketsCloud client. They measured failure behavior, not production
frequency. See [sync recovery](../backend/integrations.md#sync-recovery)
and the [HTTP contract](../api.md#long-running-actions-202-accepted) for
the resulting changes.

## Cases to keep covered

- Delaying a pending command for 31 minutes failed it before execution.
  Holding the source lock through retry exhaustion left another run pending.
  Test queue delay and abandoned execution separately.
- Cancelling a scheduled import left a running row that blocked the next
  trigger. Redelivery needs the original run ID.
- Failing the second PostgreSQL signal changed a committed success to
  failure. A missed refresh must leave the terminal result intact.
- A vendor failure after 200 tickets left a committed batch. A successful
  scheduler invocation alone could hide a failed import.

## Open measurements

Measure run time by source and oldest pending work before changing timeouts
or concurrency. Check cleanup completion and vendor success independently
of queue health. Monitor dead letters before their seven-day expiry.

Before exposing any [queue dashboard](https://critterwatch.jasperfx.net/ui/dead-letters),
check access and redaction with synthetic messages. Broadcast jobs can contain
private text. Replay needs separate authorization and an audit trail.
