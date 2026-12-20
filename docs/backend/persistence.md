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
at startup. It applies migrations and ensures festival settings and system accounts exist.
Review the [EF deployment considerations](https://learn.microsoft.com/en-us/ef/core/managing-schemas/migrations/applying#apply-migrations-at-runtime)
before changing the single API deployment or its database privileges.
