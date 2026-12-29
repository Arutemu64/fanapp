# Persistence and transaction management

[FanFanDbContext](../../backend/FanFan.Api/Data/FanFanDbContext.cs) maps the PostgreSQL model.
Keep mappings with the corresponding data types. Use the request cancellation token
for queries and saves. Use a transaction for changes that must commit together,
including durable Wolverine messages.

Use the registered [NpgsqlDataSource](https://www.npgsql.org/doc/basic-usage.html)
for rate limits, cooldown leases and email code issuance. These commands commit
independently so a failed request still counts toward the attempt limit. Consume
the code in the request transaction so a rollback leaves it usable.

Run `just backend-generate AddExample` from the root after a model change.
Review the generated migration, including rollback, and the snapshot in
[Data/Migrations](../../backend/FanFan.Api/Data/Migrations/). Backfill existing rows
before requiring new fields. Test against a populated disposable database.
Run `just backend-check-migrations` and `just backend-test`.

Compose enables [DatabaseInitializer](../../backend/FanFan.Api/Data/DatabaseInitializer.cs)
during [host startup](https://learn.microsoft.com/en-us/dotnet/core/extensions/generic-host#host-lifetime).
Its `StartingAsync` method applies migrations and ensures festival settings exist
after options validation and before Data Protection reads its key ring.
Review the [EF deployment considerations](https://learn.microsoft.com/en-us/ef/core/managing-schemas/migrations/applying#apply-migrations-at-runtime)
before changing the single API deployment or its database privileges.

[FestivalSettingsEntity](../../backend/FanFan.Api/Data/Entities/FestivalSettingsEntity.cs)
maps to the existing PostgreSQL `app_settings` row. [SeedData](../../backend/FanFan.Api/Data/SeedData.cs)
keeps the original March 2027 dates for first installs and recovery of a
missing row when startup migrations are enabled. Leave that baseline fixed.
Changing [EF model-managed data](https://learn.microsoft.com/en-us/ef/core/modeling/data-seeding#model-managed-data)
can generate a migration that overwrites organizer changes.

## Sync run history

`TrackSyncRuns` adds nullable trigger and ticket count columns. Existing rows
keep their status and result text. An unknown trigger stays null because an
old unattended run and a deleted organizer can both have no actor. Rollback
drops only those three columns. Back up the database first if you need to
preserve trigger attribution or counts from incomplete imports.

## Notification batches

Stop API writers before applying `NotificationBatches`. The migration fills
the inbox batch ID from existing deliveries, falling back to the notification
ID for inbox-only rows. It also recovers the current act for start alerts
from schedule history. Deploy the new API before resuming writes. Old versions
omit the required batch ID. Rollback drops both new fields and the batch index.
It preserves the inbox and delivery records. Older servers cannot signal live
updates for inbox-only rows, so clients need to refresh after a rollback.

## Removing automation accounts

Stop old API instances and sync workers before applying `RemoveAutomationAccounts`.
Back up the database first. The migration copies the FestEngine grant into
`app_settings.fest_engine_enabled` and marks existing schedule changes before
deleting the two reserved users. Check the switch in festival settings and
confirm that historical FestEngine edits still show their source.

Rollback recreates the users, restores the effective schedule grant and links
FestEngine changes and their mailings back to the bot. It cannot distinguish
old unattended syncs from runs whose organizer was deleted. Those references
stay null. Restore the backup if you need the original grants, account
metadata or notifications delivered to the removed accounts.
