# PostgreSQL upgrade

[Deployment guide](../deployment.md) · [All tasks](../README.md)

Use the [production Compose settings](../deployment.md#one-time-setup) for server commands.

## Upgrading from PostgreSQL 18 to 19

Use [dump and restore](https://www.postgresql.org/docs/19/upgrading.html) for
this single-database setup. Rehearse on an isolated host first. Allow space for
both clusters and the dump. Record the current Compose project name, release,
image digests and environment for rollback. Keep the same database credentials.
If you created extra roles or tablespaces, recreate them before restoring.

1. With the **18** configuration still active, block traffic and stop all
   writers, including external jobs. Run each step only after the previous one
   succeeds. Use a new dump filename for each attempt.

   ```sh
   docker compose stop frontend api worker migration pgbackup
   umask 077
   docker compose exec -T db sh -c 'pg_dump -U "$POSTGRES_USER" -d "$POSTGRES_DB" -Fc -Z zstd' > backups/pre-19.dump
   docker compose exec -T db pg_restore --list < backups/pre-19.dump > /dev/null
   ```

2. Copy the dump off-host, verify its checksum and record key table counts.
   Run `docker compose down` **without `-v`** to retain the 18 volume.
   Install the new Compose files. Set `COMPOSE_PROJECT_NAME` in the server's
   `.env` to an unused name such as `fanfan-pg19`. Keep that name for future
   deployments. This gives 19 a fresh project-scoped volume. Check for shell
   overrides with `docker compose config | head -1`. Confirm that
   `docker volume ls` shows no existing volume for the new project.

3. Start only the new database and restore before running app migrations.

   ```sh
   docker compose pull
   docker compose up -d --wait db
   docker compose exec -T db sh -c 'pg_restore -U "$POSTGRES_USER" -d "$POSTGRES_DB" --single-transaction --exit-on-error' < backups/pre-19.dump
   docker compose exec -T db sh -c 'vacuumdb -U "$POSTGRES_USER" -d "$POSTGRES_DB" --analyze-in-stages'
   ```

4. Compare row counts, inspect pending jobs and check the Alembic revision.
   Once ready to accept writes, run `just deploy`, check the API and
   [verify a new backup](backups.md#verify-a-backup-periodically) before reopening traffic.

For rollback before any new writes, stop the 19 project with `docker compose down`
without `-v`. Restore the old files, image pins and project name, then start the
18 stack on its retained volume. Once workers or clients write to 19, reconcile
those changes before switching back. A plain revert can lose data.
