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
images ship festival branding excluded from the MIT grant.

From a fork, five things need to change:

1. **Branding.** Replace the [excluded assets](../NOTICE.md#festival-branding-and-artwork) — app
   icons, favicons, the sidebar/login logo, venue maps and hero art — and the
   name, description and `theme_color` in
   [`frontend/static/manifest.json`](../frontend/static/manifest.json).
   [frontend setup](frontend/state.md) lists the icon format constraints the swaps must
   respect (maskable safe-zone padding, the transparent push badge, the
   `dark:invert` logo).
2. **Actions variables.** Set the `PUBLIC_SENTRY_*` values if you use Sentry and the `PUBLIC_UMAMI_*` values if you use Umami. Leave a variable unset to disable its feature. Set
   `PUBLIC_SITE_URL` to your public origin (no trailing slash) so the social
   share preview's `og:image`/`og:url` are absolute — Telegram and other
   crawlers drop relative image URLs (see [frontend setup](frontend/state.md)). Left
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

`backups/` is created by `just deploy` (see [Backups and restore](deployment/backups.md#backups-and-restore)).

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

Set [`IMAGE_TAG`](deployment/operations.md#pinning-a-build-and-rolling-back) in the same file before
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

**Existing PostgreSQL 18 installations** need the [one-time upgrade](deployment/upgrade.md#upgrading-from-postgresql-18-to-19)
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

## Task guides

- [PostgreSQL upgrade](deployment/upgrade.md) <a name="upgrading-from-postgresql-18-to-19"></a>
- [Workers, users, permissions and rollback](deployment/operations.md) <a name="worker-and-queue"></a> <a name="creating-a-user"></a> <a name="granting-organizer-permissions"></a> <a name="pinning-a-build-and-rolling-back"></a>
- [Monitoring and error reporting](deployment/monitoring.md) <a name="monitoring"></a> <a name="error-reporting-during-a-convention"></a>
- [Backups and recovery](deployment/backups.md) <a name="backups-and-restore"></a> <a name="download-the-backups"></a> <a name="verify-a-backup-periodically"></a> <a name="restore-for-real"></a>
- [Sizing and reverse proxy](deployment/proxy.md) <a name="sizing-and-tuning-for-a-small-vps"></a> <a name="reverse-proxy-caddy-https-and-http-testing"></a> <a name="compression-and-the-sse-exception"></a> <a name="stopping-the-api-with-sse-streams-open"></a> <a name="caddy-as-its-own-container-shared-proxy-network"></a>
- [Publishing images](deployment/images.md) <a name="ci-image-publishing"></a>
