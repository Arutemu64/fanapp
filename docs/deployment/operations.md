# Workers, users, permissions and rollback

[Deployment guide](../deployment.md) · [All tasks](../README.md)

Use the [production Compose settings](../deployment.md#one-time-setup) for server commands.

## Worker and queue

Start one `worker` with the API image after `migration` succeeds. The first
deployment of [ADR-0053](../adr/0053-transactional-postgres-jobs.md) assumes a fresh
installation. The migration discards old outbox data. Rolling back that migration
also removes the new queue. Stop workers before restoring a backup and inspect
pending sends before restarting them.

The worker runs periodic jobs in `TIMEZONE` (default `Europe/Moscow`). Set
`SCHEDULER__SYNC_TCLOUD_CRON` and `SCHEDULER__SYNC_COSPLAY2_CRON` to five-field
cron expressions to enable vendor syncs. Blank disables a schedule. The three
retention defaults are listed in `.env.example`. Recovery runs every minute.
A stopped worker cannot schedule new ticks. Check sync history after downtime.

Check for a growing backlog, failed jobs, ambiguous outcomes and expired leases.
Use the following queries on the application database without printing payloads.

```sql
SELECT task_name, status, count(*), min(scheduled_at)
FROM jobstore.procrastinate_jobs
WHERE status IN ('todo', 'doing', 'failed')
GROUP BY task_name, status;

SELECT channel, status, count(*), min(due_at)
FROM notification_deliveries
WHERE status IN ('pending', 'sending', 'failed', 'retry', 'ambiguous')
GROUP BY channel, status;
```

Investigate a growing backlog before adding replicas. Telegram and VK rate
limits are shared within a process. Multiple workers multiply those limits.

## Creating a user

Most accounts self-register (email code or a linked social account). To seed the
first organizer before any of that is set up — a fresh deployment has no users —
create one with the operator CLI. The password is prompted (never passed as an
argument, so it stays out of shell history) and confirmed:

```sh
docker compose run --rm --no-deps api cli users create <username>
```

`--role` defaults to `organizer` (a CLI-created account is a staff account, and only an
organizer sees the whole toolbox). The role is only a UI label — it grants no access — so pair this
with a permission grant below. On the host: `cd backend && uv run python -m
fanfan.main.cli users create <username>`.

The usual bootstrap is create-then-grant-`*`: one account, one wildcard grant,
full organizer access.

## Granting organizer permissions

Permissions are per-user rows (`schedule:manage`, `notifications:send`,
`feedback:read`, …, plus the wildcard `*` that stands in for all of them),
checked with no role-based bypass. The system user's own
grants (`sync:run`, `demo:seed`) are seeded by migration; real organizers are
granted by hand. Do it with the operator CLI rather than raw SQL — it validates
the permission name and resolves the username for you:

On a Docker deployment, run it one-off against the already-running stack.
`--no-deps` because the CLI only needs Postgres (already up); `--rm` so no
stopped container is left behind:

```sh
docker compose run --rm --no-deps api cli permissions grant <username> schedule:manage

docker compose run --rm --no-deps api cli permissions grant <username> '*'
docker compose run --rm --no-deps api cli permissions list <username>
docker compose run --rm --no-deps api cli permissions revoke <username> schedule:manage
```

Grant `'*'` (quote it so the shell does not glob it) for a superuser that clears
every permission check with one grant — the usual companion to `users create`.

Running the app outside Docker, invoke the same CLI on the host against your
configured DB:

```sh
cd backend && uv run python -m fanfan.main.cli permissions grant <username> schedule:manage
```

`grant`/`revoke` are idempotent. The command is deliberately unauthenticated —
it is the bootstrap for the first organizer's permissions, so it cannot itself
require one, and shell access to the server is the trust boundary. There is no
dedicated CLI container, and no `just` recipe: this is a rare admin operation,
not a dev-loop task, so it stays a plain CLI command with one documented home
here rather than a thin wrapper on a second surface.

Once one superuser exists, everyday grants move to the app: a `*` holder toggles
another organizer's permissions on their card under **Инструменты →
Пользователи**, and a `users:manage` holder changes roles there. The web never
grants or revokes `*` itself and never edits the caller's own access, so minting
a superuser still takes shell access.

## Pinning a build, and rolling back

1. Open a successful CI run for the commit you want to deploy. Under
   **Production images**, copy the complete `IMAGE_TAG=sha-<commit>-<run-id>-<attempt>`
   line. CI prints it after checking both images in GHCR.
2. Save the previous tag for rollback. Replace `IMAGE_TAG` in the server's
   `.env` and clear any shell override with `unset IMAGE_TAG`.
3. Run `docker compose config --images` and check that all Fanapp services
   use the same tag. Run `just deploy`.

For rollback, check that the database and settings still support the older
build, then restore its tag and redeploy. Every attempt gets a separate tag so retries cannot
overwrite a deployed pair. If publishing or verification fails, use **Re-run all
jobs** to rebuild both images under the same new tag.
