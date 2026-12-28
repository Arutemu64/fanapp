# Backups and recovery

[Deployment guide](../deployment.md) · [All tasks](../README.md)

Use the [production Compose settings](../deployment.md#one-time-setup) for server commands.

## Backups and restore

The `pgbackup` service (`ops` profile, in
[`compose.yaml`](../../compose.yaml)) runs
[`prodrigestivill/postgres-backup-local`](https://github.com/prodrigestivill/docker-postgres-backup-local),
pinned to the same Postgres major as `db` — `pg_dump` refuses to dump a server
newer than itself, so the two image tags **must** move together on every major
bump. It takes a logical dump of the whole database every 6h plus one on start,
in `pg_dump`'s custom format (`-Fc`, zstd-compressed, `.dump`). Custom format is
restored with `pg_restore`, which can load the whole database or pick single
tables out of it
([pg_dump docs](https://www.postgresql.org/docs/19/app-pgdump.html)).

Docker bind-mounts the host directory `backups/` next to `compose.yaml`.
`just deploy` restricts access to the directory owner.

| Folder             | Holds                                                     |
| ------------------ | --------------------------------------------------------- |
| `backups/last/`    | every dump from the last 24h, `<db>-YYYYMMDD-HHMMSS.dump` |
| `backups/daily/`   | the newest dump of each day, kept 7 days                  |
| `backups/weekly/`  | the newest dump of each ISO week, kept 4 weeks            |
| `backups/monthly/` | the newest dump of each month, kept 6 months              |

The `daily`/`weekly`/`monthly` files are hard links to the dump in `last/`, not
copies, and each folder has a `<db>-latest.dump` symlink to its newest file.

**Two limits to know before you rely on it.** These are logical dumps, so there
is no point-in-time recovery — a restore loses everything written since the last
6-hourly dump. And `backups/` sits **on the same host as the database**: a lost
or wiped host takes it with it unless you pull copies off it (below).

The health of the backup loop is monitored — the `pgbackup` container reports
unhealthy once the last dump is older than the schedule (see its `healthcheck` in
Compose), so a silently failing backup shows up in `docker ps` and any prober
watching container health.

### Download the backups

Pull them from your own machine — the server holds no credentials for wherever
the copies end up, so a compromised server cannot reach them:

```sh
rsync -aH --exclude=last/ <user>@<server>:<deploy-dir>/backups/ ~/fanfan-backups/
```

- `-H` keeps the hard links, so each dump transfers once instead of up to four
  times; `-a` alone does not preserve them
  ([rsync(1)](https://download.samba.org/pub/rsync/rsync.1)).
- `last/` is skipped because `daily/` already holds a hard link to the newest
  dump; pulling it as well only piles up 6-hourly copies on your machine.
- **Never add `--delete`.** Without it a wiped or tampered `backups/` on the
  server cannot delete your copies. The flip side is that `~/fanfan-backups/`
  only grows: prune it by hand.
- Use the SSH user that ran `just deploy`: `backups/` is mode `700`, owned by
  that user, so other accounts cannot read it. Start the stack with
  `just deploy` rather than a bare `docker compose up` — Docker would create
  `backups/` root-owned and world-readable instead.

Optionally give the pull its own SSH key that can do nothing but read
`backups/`, via rsync's read-only `rrsync` wrapper
([rrsync(1)](https://download.samba.org/pub/rsync/rrsync.1)) and OpenSSH's
`restrict` ([sshd(8)](https://man.openbsd.org/sshd.8)). In the server user's
`~/.ssh/authorized_keys`:

```text
command="rrsync -ro <deploy-dir>/backups",restrict ssh-ed25519 AAAA... backup-pull
```

Paths are then relative to `backups/`, so pull with
`rsync -aH --exclude=last/ -e "ssh -i ~/.ssh/backup-pull" <user>@<server>: ~/fanfan-backups/`.

The dumps hold attendees' personal data, so keep the machine you pull to on an
encrypted disk.

### Verify a backup periodically

Use a trusted archive. A PostgreSQL dump can execute code during restoration.
Check the checksum against your off-host copy. Rehearse on an isolated host
first. Allow room for the original database, a restored copy and transaction logs.

Run [the recovery script](../../scripts/restore.sh) from the deployment directory
with the production Compose files and profiles active. Copy the script there if
the server only has the runtime files. Check the project and running database
with `docker compose ps`. Use the actual path to a custom-format dump.

```sh
sh scripts/restore.sh verify backups/daily/fanfan-latest.dump
```

The script checks the archive list, creates a separate database from
`template0`, then restores the entire dump in one transaction. Check the latest EF migration in `__EFMigrationsHistory`
and compare the counts from `Users` and `ScheduleEntries` with the expected values.
Append `--expect-user EMAIL` to fail verification if the restored `Users` table
has no row with that exact email address.
This procedure requires a dump from the ASP.NET deployment.
Verification removes only its own temporary database after successful queries.
A failed restore or check leaves the named staging database for inspection.
Resolve the error before retrying. Each attempt creates a new database.

### Restore for real

1. Block traffic and stop external writers. Confirm the Compose project, image
   versions, credentials and recovery point. Save a fresh off-host backup of the
   current state. Verify the selected dump as described above. Recreate any
   extra roles and tablespaces first.
2. Run the command below. It restores a new copy while the original is intact.
   Compare the counts and revision before typing the database name. Record the
   printed staging and previous database names.

   ```sh
   sh scripts/restore.sh restore backups/daily/fanfan-latest.dump
   ```

3. After confirmation the script stops app services and backups. It swaps
   database names in one transaction and leaves services stopped. Active
   database connections can block the switch. On any failure keep traffic
   blocked, inspect service state and list databases before taking further action.

   ```sh
   docker compose exec db sh -c 'psql -U "$POSTGRES_USER" -d postgres -c "\\l"'
   ```

4. Verify the active database, schema revision, row counts and pending jobs.
   Review the effects of replaying queued jobs. When ready to accept writes,
   follow [deployment](../deployment.md#deploying), check [health](monitoring.md#monitoring) and verify a
   fresh backup before reopening traffic.

Before any new writes, you can roll back with services stopped. Connect to
`postgres`, rename the restored database to an unused name and rename the
recorded previous database back to the configured name in one transaction.
After writes resume, reconcile changes before switching back. Retain the old
database under the same access and retention controls as other production data.

See PostgreSQL's [restore options](https://www.postgresql.org/docs/current/app-pgrestore.html)
and [database rename requirements](https://www.postgresql.org/docs/current/sql-alterdatabase.html).

## Move an older installation to a restricted database owner

The [PostgreSQL image](https://hub.docker.com/_/postgres) runs initialization
scripts only on empty storage. An older volume where `Database__User` is a
superuser will fail the new database health check. Changing the password in
`.env` does not update a role in an existing volume.

1. With the previous release and its Compose settings, block writes, stop the API
   and take a fresh custom-format dump. Keep a verified off-host copy and the
   original volume. Stop the old project without removing its volumes.
2. Use a separate deployment directory with a distinct Compose project name and
   an empty volume. Keep the application role name from the dump. It must differ
   from `postgres`. If it was `postgres`, have a database administrator remap
   ownership to a dedicated role before proceeding. Preserve the deployment keys.
3. Apply the [new production settings](../deployment.md#one-time-setup) and run
   `docker compose up -d --wait db`. Confirm the project and volume before restoring.
   The [initialization script](../../deploy/init-db.sql) creates the application
   role and assigns it ownership of the database.
4. [Verify the dump](#verify-a-backup-periodically), then follow the
   [restore procedure](#restore-for-real) in the new project. The local
   `postgres` account creates the staging database for the application owner.
   Verification reads the tables as that owner. Check the restored data and
   permissions before reopening traffic. Keep the previous project stopped.

For throwaway development data, use a fresh checkout with a distinct project
name and run `just dev`. Keep the old volume until you know its data is dispensable.
