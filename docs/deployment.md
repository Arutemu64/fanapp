# Deployment

The server runs the **prebuilt** GHCR images instead of building from source —
see [`deploy/compose.prod.yaml`](../deploy/compose.prod.yaml). Only the
application _build_ moves to CI; the runtime config stays on the host. To test
the exact same images locally first, build them from your working tree with
`just run-prod` (no registry needed).

## Reusing this for another event

The published GHCR images are built for the FAN FAN deployment. They are fine to
pull for a look, but they are not a base to run your own event on — fork the
repository and publish images from your fork instead.

Two things make them deployment-specific. The frontend is a static SPA, so its
`PUBLIC_*` values are inlined into the bundle at build time (see
[frontend.md](frontend.md)) from this repository's Actions variables:
`PUBLIC_SENTRY_DSN` points at our error-reporting project. And both
images ship the festival branding, which the [README's license
section](../README.md#license) excludes from the MIT grant.

From a fork, five things need to change:

1. **Branding.** Replace the excluded asset paths listed in the README — app
   icons, favicons, the sidebar/login logo, venue maps and hero art — and the
   name, description and `theme_color` in
   [`frontend/static/manifest.json`](../frontend/static/manifest.json).
   [frontend.md](frontend.md) §2 lists the icon format constraints the swaps must
   respect (maskable safe-zone padding, the transparent push badge, the
   `dark:invert` logo).
2. **Actions variables.** Set the `PUBLIC_SENTRY_*` values if you use Sentry and the `PUBLIC_UMAMI_*` values if you use Umami. Leave a variable unset to disable its feature. Set
   `PUBLIC_SITE_URL` to your public origin (no trailing slash) so the social
   share preview's `og:image`/`og:url` are absolute — Telegram and other
   crawlers drop relative image URLs (see [frontend.md](frontend.md) §2). Left
   unset, links still work but unfurl without a preview image.
3. **A build.** A variable change alone does not trigger a publish — run
   [`CI`](../.github/workflows/ci.yml) manually from the Actions tab afterwards,
   selecting the `main` branch, or push to `main`. Copy the verified
   `IMAGE_TAG` from the successful run summary to the server’s `.env`.
4. **Image names.** The `image:` lines in
   [`deploy/compose.prod.yaml`](../deploy/compose.prod.yaml) name
   `ghcr.io/arutemu64/…`; point them at your fork's packages.
5. **Runtime settings.** Set `TIMEZONE` to the venue’s IANA timezone (default
   `Europe/Moscow`). Set `BOT__USERNAME` without `@` for the Telegram link and
   `VK__GROUP_ID` for VK. Recreate the backend services after changes. Clients
   refresh the public values on startup and reconnect.

When upgrading, deploy the API first. Move any overrides from `PUBLIC_TIMEZONE`,
`PUBLIC_TELEGRAM_BOT_USERNAME` and `PUBLIC_VK_GROUP_ID` to the server settings
above. Remove those old names, `PUBLIC_VAPID_KEY` and `PUBLIC_API_URL` from
local files and CI. The SPA always uses same-origin `/api`. Proxy that path
to your backend, even if it runs on another host.

Everything else — database, Telegram (login + notifier), SMTP, TicketsCloud,
Cosplay2 — is runtime config in `.env` and needs no rebuild.

## Backend startup checks

The production overlay forces `APP_ENV=prod` for both API and worker. Set
`APP_ENV=prod` in the server file for host commands too. Before restarting the API, worker or CLI, check the following values in the server's environment.

- Set `WEB__PUBLIC_URL` to an HTTPS URL and leave `WEB__COOKIE_SECURE` at its secure production default or set it to `True`. Leave `DEBUG__ENABLED` unset or set it to `False`.
- Use a random `WEB__SECRET_KEY` of at least 32 characters. `just bootstrap` generates one for the template placeholder. Keep an existing strong key stable.
- Configure all five `MAIL__*` values shown in [the template](../.env.example) for a STARTTLS server. Staging also requires SMTP. Only `APP_ENV=dev` can omit SMTP and log email bodies containing login codes.
- Set `PUSH__SUBSCRIBER` to a real contact email. Match `PUBLIC_SITE_URL` to the backend origin and the CI build. Preflight cannot inspect values baked into a published SPA.
- Use ports from 1 through 65535 and positive session lifetimes, touch thresholds and mail timeouts. Database timeouts accept zero to keep the PostgreSQL default.

## What the server needs on disk

Cloning the repo is the simplest way to get all of it, but only three things are
read at runtime:

| Path                                        | Why                                                                                                                           |
| ------------------------------------------- | ----------------------------------------------------------------------------------------------------------------------------- |
| `compose.yaml` + `deploy/compose.prod.yaml` | Service definitions; `just deploy` passes both. The `migration` service reads the `alembic.ini` baked into the backend image. |
| `.env`                                      | All runtime config. Start from `.env.example`.                                                                                |
| `secrets/`                                  | VAPID PEM keys, mounted read-only. Ships empty — the keys are yours.                                                          |

`backups/` is created by `just deploy` (see [Backups and restore](#backups-and-restore)).

## One-time setup

```sh
docker login ghcr.io          # use a read-only PAT / deploy token, not a password
just bootstrap               # fresh checkout only, then configure the server values above
# Put the VAPID keys in secrets/ and make them readable by the container user
# (backend runs as uid 999):
chmod 600 .env secrets/*.pem
chmod 711 secrets
sudo chown 999:999 secrets/*.pem
```

A server using only published images can receive a prepared `.env` and `secrets/`
from a trusted machine over a secure channel. Keep the existing credentials and
database project name when upgrading. Run bootstrap before handing ownership to
the container user.

The static frontend receives no runtime environment in production. Its dev
server receives only public values and development options. The migration
container receives database settings only. Compose maps the same database
credentials into each consumer so a shell override applies consistently.
[Compose interpolation](https://docs.docker.com/compose/how-tos/environment-variables/variable-interpolation/)
requires the database user, name and password before startup.

Uncomment these lines in the server's `.env`. On an existing server, update
`COMPOSE_FILE` before running Compose with the new file layout.

```dotenv
COMPOSE_FILE=compose.yaml:deploy/compose.prod.yaml
COMPOSE_PROFILES=core,ops
```

Set [`IMAGE_TAG`](#pinning-a-build-and-rolling-back) in the same file before
running any production Compose command. Existing servers that tracked
`latest` must also switch to a verified tag. CI no longer updates `latest`.

Keep `compose.yaml` at the repository root. [Compose resolves relative paths](https://docs.docker.com/compose/how-tos/multiple-compose-files/merge/)
in both files from the first file's directory.

Compose reads both from the project `.env`
([Compose pre-defined variables](https://docs.docker.com/compose/how-tos/environment-variables/envvars/)),
so every bare `docker compose` command on the server — `pull`, `up`, `run`,
`exec`, `logs` — targets the deployed stack without repeating
`-f compose.yaml -f deploy/compose.prod.yaml --profile core --profile ops`.
The commands below assume it. Leave them commented on a dev machine: there a bare
`docker compose` would drive the prod overlay.

Generate the VAPID keys with `just bootstrap` (or `just backend-generate-vapid`)
on any machine and copy the PEMs across. The API checks the pair and exposes
only the public key. If either PEM is unreadable or they disagree, new push
enrollment is disabled. Preserve the pair across releases so existing devices
can keep their subscriptions.

### Telegram login: register the URLs with BotFather

Add `telegram` to `WEB__ENABLED_OAUTH_PROVIDERS`. The list defaults to
`[]`. Set it to `["vk"]` explicitly if your installation relied on the
old VK default. Login needs the corresponding client ID and secret. The login
screen reads the enabled list from `/api/auth/oauth/providers`, and the start
routes reject a provider left off it.

Telegram login then needs one more step that is not in `.env`. In
[@BotFather](https://t.me/BotFather), open **Bot Settings → Web Login** and
register, for your domain:

| Kind         | Value                                                  |
| ------------ | ------------------------------------------------------ |
| Origin       | `https://example.com`                                  |
| Redirect URI | `https://example.com/api/auth/oauth/telegram/callback` |

**One URI, because login and account linking share one callback** — they are told
apart by an intent stored in the OAuth state, not by the URL. A **second provider
gets its own** callback URI (`.../auth/oauth/<provider>/callback`) rather than
joining this one: RFC 9700 §4.4.2.2 wants a distinct redirect URI per issuer, and
that is the app's mix-up defence because Telegram does not support the RFC 9207
`iss` response parameter. Do not "simplify" the providers onto a shared callback.

The same screen shows the Client ID and Client Secret that `BOT__CLIENT_ID` and
`BOT__CLIENT_SECRET` want. Telegram only processes logins and redirects for
pre-registered URLs, so a bot with correct credentials but an unregistered URL
fails on Telegram's own authorization page and leaves nothing in the app logs to
explain it.

The `/api` prefix is Caddy's (`handle_path /api*`), which the backend mirrors via
uvicorn's `root_path` — that is why the callback URL the app generates carries it.
Re-register the URI whenever the domain changes; the app derives it from the
incoming request, so a mismatch surfaces as Telegram refusing the login rather
than as an error on our side.

### VK notifications: turn on bot features

VK notifications carry a link button, and VK accepts keyboards only from a
community with bot features on. In the community, open **Управление →
Сообщения → Настройки для бота** and turn on **Возможности ботов**. Without it
every send fails with error 912, and the worker logs "VK refused the
notification keyboard" and drops the message.

## Deploying

**Existing PostgreSQL 18 installations** need the [one-time upgrade](#upgrading-from-postgresql-18-to-19)
before running `just deploy`. Fresh installations can deploy directly.

```sh
just deploy                   # validate, pull, check the target image, then start
# or, with COMPOSE_FILE / COMPOSE_PROFILES set and no `just` on the server:
mkdir -p backups && chmod 700 backups
docker compose config --quiet &&
  docker network inspect proxy >/dev/null &&
  docker compose pull &&
  docker compose run --rm --no-deps -T api python -m fanfan.main.doctor --production &&
  docker compose up -d --wait --wait-timeout 300 --remove-orphans
```

The preflight runs in a disposable API container as the image user with the
actual read-only key mount. It validates configuration and key access without
starting dependencies or connecting to SMTP or the database. A failure stops the
recipe before migrations and service replacement. The external `proxy` network
must already exist. Images predating the doctor module need the corresponding
older deployment recipe when rolling back.

Migrations run
automatically via the `migration` service before the API starts.

`--wait` blocks until every service is running or healthy and exits non-zero if
one is not, so a broken release fails the command instead of looking deployed
([`docker compose up`](https://docs.docker.com/reference/cli/docker/compose/up/)).
The one-shot `migration` container exiting 0 does not trip it, because the app
services gate on it with `service_completed_successfully`. `just deploy` caps the
wait at 300s, which covers `pgbackup`'s on-start dump. `--remove-orphans` stops
containers of services the Compose files no longer define.

### Upgrading from PostgreSQL 18 to 19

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
   [verify a new backup](#verify-a-backup-periodically) before reopening traffic.

For rollback before any new writes, stop the 19 project with `docker compose down`
without `-v`. Restore the old files, image pins and project name, then start the
18 stack on its retained volume. Once workers or clients write to 19, reconcile
those changes before switching back. A plain revert can lose data.

### Worker and queue

Start one `worker` with the API image after `migration` succeeds. The first
deployment of [ADR-0053](adr/0053-transactional-postgres-jobs.md) assumes a fresh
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

### Creating a user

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

### Granting organizer permissions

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

### Pinning a build, and rolling back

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

## Monitoring

Two layers watch health, and they catch different failures — keep both:

- **Container healthchecks** include a worker check for a PostgreSQL heartbeat
  within 45 seconds. The frontend NGINX container
  probes its own `/healthz` (a dedicated `return 200`, `access_log off` location
  in [`nginx.conf`](../frontend/nginx.conf)); the backing services and API carry
  their own. These answer "should this container restart?" and drive Compose's
  `depends_on: condition: service_healthy` ordering. They are blind to anything
  upstream of the container — DNS, TLS, the reverse proxy, the host.
- **External uptime monitoring** (outside-in) is what catches those. Point any
  prober at the public origin; a plain HTTP GET/HEAD is enough. We use
  [GlitchTip](https://glitchtip.com/documentation/uptime-monitoring/), which also
  doubles as the Sentry-compatible sink for the `PUBLIC_SENTRY_DSN` errors the
  frontend already emits — but any uptime service works.

Set up **two** monitors so an alert names which half is down — the frontend is
deliberately decoupled from the API (see the `depends_on` note in
[`compose.yaml`](../compose.yaml)), so the SPA keeps serving while the
backend is down:

| Monitor | URL                                 | Green means                                                       |
| ------- | ----------------------------------- | ----------------------------------------------------------------- |
| Site    | `https://<domain>/healthz`          | NGINX is serving the static SPA                                   |
| API     | `https://<domain>/api/debug/health` | The backend is up (Caddy strips `/api` → backend `/debug/health`) |

Both are unauthenticated and cheap. Note the site check only confirms NGINX
returns `200` — not that the SPA bundle boots; for that you'd need synthetic
browser monitoring, which HTTP uptime checks don't cover.

### Error reporting during a convention

The Sentry/GlitchTip sink (`DEBUG__SENTRY_DSN` backend, `PUBLIC_SENTRY_DSN`
frontend) catches more than crashes. Two burst-specific signals report through it
so venue-network failures that never throw are still visible: **push
subscription** failures the attendee actually hit (missing VAPID key, an
incomplete subscription, a backend rejection, or `pushManager.subscribe` throwing
— tagged `push_outcome`) and the **realtime SSE stream giving up** after its
retries (`sse_outcome:failed`, one issue per outage, with the reason and attempt
count). Routine reconnects stay as buffered breadcrumbs, so they cost nothing
until a real event ships and then explain what led to it.

Because real usage arrives in just **two short convention weekends a year**, treat
those windows as the time to collect at full resolution: raise the trace and
profile sample rates (`DEBUG__SENTRY_TRACES_SAMPLE_RATE` → `1.0`,
`DEBUG__SENTRY_PROFILES_SAMPLE_RATE` → `1.0`, and the frontend's
`PUBLIC_SENTRY_TRACES_SAMPLE_RATE` in step) for the weekend, then drop them back.
The bounded burst makes 100% sampling cheap, and the off-season default keeps the
sink quiet the rest of the year.

The backend profile rate samples continuous profiling sessions. Sampled sessions
collect profiles while a trace is active.

## Backups and restore

The `pgbackup` service (`ops` profile, in
[`compose.yaml`](../compose.yaml)) runs
[`prodrigestivill/postgres-backup-local`](https://github.com/prodrigestivill/docker-postgres-backup-local),
pinned to the same Postgres major as `db` — `pg_dump` refuses to dump a server
newer than itself, so the two image tags **must** move together on every major
bump. It takes a logical dump of the whole database every 6h plus one on start,
in `pg_dump`'s custom format (`-Fc`, zstd-compressed, `.dump`). Custom format is
restored with `pg_restore`, which can load the whole database or pick single
tables out of it
([pg_dump docs](https://www.postgresql.org/docs/19/app-pgdump.html)).

The dumps land in `backups/` next to `compose.yaml` on the host (a bind
mount; `just deploy` and `just run-prod` keep it owner-only):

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

`docker ps` health only says a dump _ran_, not that it can be _loaded_. Load the
newest one into a throwaway database — never the live one — and check the row
counts of a couple of core tables look right. The commands read the database
user and name from the `db` container's own environment (`POSTGRES_USER`,
`POSTGRES_DB`), since Compose does not export `.env` into your shell:

```sh
docker compose exec db sh -c 'createdb -U "$POSTGRES_USER" restore_check'
docker compose exec -T db sh -c \
  'pg_restore -U "$POSTGRES_USER" -d restore_check --single-transaction --exit-on-error' \
  < backups/last/<db>-latest.dump
docker compose exec db sh -c 'psql -U "$POSTGRES_USER" -d restore_check'   # look around
docker compose exec db sh -c 'dropdb -U "$POSTGRES_USER" restore_check'
```

`<db>` is the database name, `DB__NAME` in `.env`.

`pg_restore -l < <file>` lists a dump's contents without loading it — a quick
check that a downloaded file is a readable archive, but not proof it restores.

### Restore for real

Only into a database you intend to overwrite. Stop the app services first so
nothing writes mid-restore, recreate the database empty, then load the dump:

```sh
docker compose stop api frontend migration worker pgbackup
docker compose exec db sh -c \
  'dropdb -U "$POSTGRES_USER" --force "$POSTGRES_DB" && createdb -U "$POSTGRES_USER" "$POSTGRES_DB"'
docker compose exec -T db sh -c \
  'pg_restore -U "$POSTGRES_USER" -d "$POSTGRES_DB" --single-transaction --exit-on-error' \
  < backups/daily/<file>.dump
docker compose start api frontend migration worker pgbackup
```

`--single-transaction` makes the load all-or-nothing, so a failed restore leaves
an empty database to retry into rather than a half-loaded one. Pick an older
copy from `daily/`, `weekly/` or `monthly/` to roll further back — or a file
from `~/fanfan-backups/`, piped in the same way. A restored dump carries table
data and DDL but not roles; the database user comes from `.env`, as on a fresh
install.

## Sizing and tuning for a small VPS

The Compose resource limits and database settings are budgeted for the smallest
target host — a **1-vCPU / 2 GB** VPS — and documented inline where they are set.
The shape of it:

- **Resource limits** (`deploy.resources.limits` in
  [`compose.yaml`](../compose.yaml)) are sized so the steady-state
  memory total of the long-running services (`core` + `ops` profiles) is 1184 MiB.
  The one-shot `migration` limit applies only while it runs at deploy.
  A `cpus` limit may never exceed the host's core count or the container fails to
  create. Plain `docker compose up` (non-swarm) enforces `limits` only —
  `reservations` are ignored ([docker/compose#10046](https://github.com/docker/compose/issues/10046)) —
  so the file sets limits and nothing else. Raise everything to match a bigger host.
- **Postgres** otherwise runs on image defaults; the `db` service overrides only
  the ones wrong for this host — `effective_cache_size` (image default 4 GB
  overstates the page cache available here), `random_page_cost` /
  `effective_io_concurrency` (SSD, not spinning disk), `jit=off` (don't spend the
  single core JIT-compiling OLTP queries), and `max_connections` (tracks the pools
  below). `shared_buffers` stays at the 128 MB default — ~28% of the container cap,
  matched to `shm_size`.
- **Connection pools** allow 20 API and 15 worker connections plus up to five
  expiring-state connections per process. Allow five more for Procrastinate and
  one dedicated API listener. With one of each process, the 60-connection cap
  leaves headroom for administration, migrations and probes.

If you move to a larger host, the levers to raise in order are: the vCPU count
(the real ceiling under load), then the memory limits, then `shared_buffers` and
`effective_cache_size` to match.

## Reverse proxy (Caddy): HTTPS and HTTP testing

The app is meant to run behind a reverse proxy that puts the frontend and the API
on **one origin**: [`deploy/Caddyfile.example`](../deploy/Caddyfile.example) routes `/api*` to
the backend and everything else to the SvelteKit frontend. Because the API is
same-origin, the browser never makes a cross-origin request, so **no CORS config
is needed**.

The frontend is a static SPA (`adapter-static`, no SSR) served by NGINX, and it
calls the API with a **relative base** (`/api`),
which resolves against whatever origin serves the app. That keeps the bundle
domain-agnostic — the same build (and the prebuilt GHCR image) works on any
domain with no rebuild (see [frontend.md](frontend.md)).

`just run-prod` exposes the apps on `127.0.0.1:3000` (frontend) and
`127.0.0.1:8000` (API); run Caddy with `deploy/Caddyfile.example` in front to reach them
on a single origin (e.g. `http://localhost`).

### Compression, and the SSE exception

`deploy/Caddyfile.example` enables `encode zstd gzip`. The win is the API: `GET
/schedule/` is unpaginated and runs to ~90 KiB, and every client refetches it on
each `schedule_updated` event, so compressing it takes ~88% off the heaviest
traffic on a venue's wifi. The frontend container serves its static assets
**uncompressed** ([`nginx.conf`](../frontend/nginx.conf)) and leaves encoding to
this proxy: Caddy skips any response that already carries a `Content-Encoding`,
so an NGINX-side gzip would pin the assets to gzip and keep zstd from the
browsers that accept it. A proxy without `encode` therefore ships the SPA
uncompressed — keep it on whatever fronts the stack.

**`/api/events` (the SSE stream) is deliberately excluded**, and the exclusion
should survive any rewrite of this file. Compression middleware buffers chunks
and withholds the response headers until the first body bytes, which delays the
`EventSource` handshake and can truncate the last event
([caddyserver/caddy#6293](https://github.com/caddyserver/caddy/issues/6293)).
Carry the carve-out over if you put a different proxy in front — with NGINX that
means keeping `text/event-stream` out of `gzip_types`.

### Stopping the API with SSE streams open

An `/events` stream never ends on its own. By default uvicorn waits for every open
connection to close before shutting down, so the api would sit out Compose's 10s
`stop_grace_period` and be SIGKILLed with its lifespan shutdown skipped. The api
service sets `UVICORN_TIMEOUT_GRACEFUL_SHUTDOWN=5`: after 5s uvicorn cancels the
remaining requests and runs the shutdown normally. Clients see the stream drop
and reconnect with backoff, the same as on any other drop. uvicorn reports the
cancellation as an error, and `adapters/debug/telemetry.py` keeps exactly those
two reports out of Sentry. If you raise the timeout, raise `stop_grace_period`
with it, so the timeout always expires first.

With the relative default you only set the origin-dependent values to match how
the browser reaches the site:

| `.env` / Caddy              | HTTPS (production)                               | HTTP (local / insecure testing) |
| --------------------------- | ------------------------------------------------ | ------------------------------- |
| `APP_ENV`                   | `prod`                                           | `dev`                           |
| Caddy site block            | your domain, e.g. `example.com { … }` (auto-TLS) | `:80 { … }` (as shipped)        |
| `WEB__PUBLIC_URL`           | `https://example.com/`                           | `http://localhost/`             |
| SPA API path                | `/api`                                           | `/api`                          |
| `WEB__COOKIE_SECURE`        | `True`                                           | `False`                         |
| `WEB__CORS_ALLOW_ORIGINS`   | unset (same-origin)                              | unset (same-origin)             |
| `Strict-Transport-Security` | add to the site block (see below)                | omit — HSTS needs HTTPS         |

`deploy/Caddyfile.example` already stamps the OWASP hardening headers
(`X-Content-Type-Options`, anti-framing, `Referrer-Policy`) on every response,
and the backend sets the same set itself so the API stays hardened behind any
proxy. HSTS is the one that is deployment-mode-specific: a browser only honours
it over HTTPS, so it is **not** in the shipped `:80` block. Under your HTTPS
`example.com { … }` block add it inside the `header` directive:
`header Strict-Transport-Security "max-age=63072000; includeSubDomains"`.

`WEB__COOKIE_SECURE=False` is **required** over plain HTTP — a `Secure` cookie is
never sent over HTTP, which would otherwise break login (including the Telegram
OAuth callback, whose state cookie follows the same flag). When you switch a host
between HTTP and HTTPS, clear its cookies first, or stale `Secure` cookies look
like an auth bug.

### Caddy as its own container (shared `proxy` network)

[`deploy/Caddyfile.example`](../deploy/Caddyfile.example) and the sections above assume Caddy
runs **on the host**, where its `reverse_proxy` targets (`127.0.0.1:3000` /
`:8000`) hit the loopback-published Compose ports directly. If instead you run a
**single global Caddy container** that fronts several independent stacks on the
VPS, that no longer holds: inside the container `127.0.0.1` is the container's
own loopback, so those targets get `connection refused`. `host.docker.internal`
does not rescue it either — it resolves to the host's _bridge_ IP, and the app
ports are bound to `127.0.0.1` only, a different interface (republishing them on
`0.0.0.0` to reach them would expose the frontend and API to the internet).

The fix is a shared Docker network. The **prod overlay**
([`deploy/compose.prod.yaml`](../deploy/compose.prod.yaml)) joins `frontend` and
`api` to an `external` network named `proxy` — the community-standard name for a
proxy-to-many-stacks network — so the proxy reaches them over Docker DNS instead
of the host. It lives in the overlay, not the base file, so local `run-dev` and
CI (base only) never require the external network to exist.

Set it up once on the server, before the first `just deploy`:

```sh
docker network create proxy
docker network connect proxy <caddy-container>   # attach your global Caddy
```

Then point the proxy at the **project-prefixed aliases**, not the bare service
names:

```caddy
# Keep the request_body cap from deploy/Caddyfile.example here too — it is what
# sheds an oversized unauthenticated upload before it reaches FastAPI.
handle_path /api* {
	request_body {
		max_size 10MB
	}
	reverse_proxy http://fanapp-api:8000
}
handle { reverse_proxy http://fanapp-frontend:80 }
```

The aliases (`fanapp-api`, `fanapp-frontend`) are deliberate: on a shared
network Docker DNS also resolves the bare `api` / `frontend`, and if another
stack on `proxy` defines a service by the same name, DNS returns both containers
and round-robins between them silently. The prefixed alias stays unambiguous no
matter what else joins the network. The internal service-to-service names
(`db` and `api` for same-stack callers) are unaffected — they
resolve on the private `backend-network` / `frontend-network` as before.

The base file's loopback host bindings (`127.0.0.1:3000` / `:8000`) are kept, so
the SSH-tunnel/debug seam still works; with alias routing the proxy no longer
depends on them.

## CI image publishing

[`ci.yml`](../.github/workflows/ci.yml) builds images for affected applications on PRs.
Backend integration tests render both Compose overlays with disposable credentials.
Main pushes, `v*` tags and manual runs run the full application suites. A manual
run on another branch only validates it. Only the publish job has
`packages: write`. It requires `CI success` and a main or `v*` ref.
Version tags also produce SemVer aliases. Use the verified build tag for
production because the two aliases can update independently.

Both image jobs lowercase their registry cache references so CI reads the cache
written by publishing. The images are rebuilt for publishing with production
build arguments and the Sentry upload secret.
