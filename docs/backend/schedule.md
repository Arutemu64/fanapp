# Schedule and stage management

[ScheduleEndpoints](../../backend/FanFan.Api/Features/Schedule/ScheduleEndpoints.cs) maps
the public programme, staff controls and signed-in users' reminder subscriptions.
The public response includes a strong ETag. Event positions count only
unskipped performances. A block heading can be a move destination.

## Import a programme

- Grant `schedule:setup` to import the [template](../../frontend/static/schedule-template.xlsx)
  and edit timings. Upload an `.xlsx` file of at most 5 MiB. ExcelDataReader reads
  shared and inline strings and stored cell values from the first sheet.
  Use numeric cells for `number` and `duration_seconds`. Date and time formats
  produce an `invalid_number` error with the row and column.
  It never evaluates formulas. Each expanded XML part is limited to
  8,388,608 characters.
- Import replaces the programme. Numbered performances keep their IDs,
  stage state and subscriptions. Headings match by title. Numberless rows
  get new IDs each time. Removing an entry deletes its subscriptions and
  changes that reference it. Validation finishes before any writes.
- Grant `schedule:manage` to move, skip or restore an event, set or clear
  the current event, and review or undo changes. Undoing a current-event
  change returns 409 if the current event has since changed.

## Commit a change

[ScheduleEditor](../../backend/FanFan.Api/Features/Schedule/ScheduleEditor.cs) serializes
writes with a PostgreSQL transaction advisory lock, including the first
import. Integer sort keys stay private. A deferred unique constraint lets
rows exchange places in one [EF transaction](https://learn.microsoft.com/en-us/ef/core/saving/transactions).
The editor checks for a retry before enforcing the announcement cooldown.
The audit record and Wolverine message commit together. The worker sends
`schedule_updated` and the browser reads the latest programme. Only a
changeover change triggers `config_updated` from the schedule settings.

Each announced change reserves a mailing ID. Undo removes the change and
cancels the mailing in the same transaction. As with broadcast recall, the
feed and unread count exclude cancelled mailings immediately. A background
job deletes the inbox rows and their delivery records. Requests already in
flight may still reach the provider.

See [notification delivery](jobs.md#notification-delivery) for expiry and retries
and [FestEngine](integrations.md#festengine) for automated stage changes.
