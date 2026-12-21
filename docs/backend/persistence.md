# Persistence and transaction management

[FanFanDbContext](../../backend/FanFan.Api/Data/FanFanDbContext.cs) maps the PostgreSQL model.
Keep mappings with the corresponding data types. Use the request cancellation token
for queries and saves. Use a transaction for changes that must commit together,
including durable Wolverine messages.

Run `just backend-generate AddExample` from the root after a model change.
Review the generated migration, including rollback, and the snapshot in
[Data/Migrations](../../backend/FanFan.Api/Data/Migrations/). Backfill existing rows
before requiring new fields. Test against a populated disposable database.
Run `just backend-check-migrations` and `just backend-test`.

Compose enables [DatabaseInitializer](../../backend/FanFan.Api/Data/DatabaseInitializer.cs)
at startup. It applies migrations and ensures festival settings exist.
Review the [EF deployment considerations](https://learn.microsoft.com/en-us/ef/core/managing-schemas/migrations/applying#apply-migrations-at-runtime)
before changing the single API deployment or its database privileges.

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
