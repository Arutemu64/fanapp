# Deployment

Deploy one ASP.NET Core image containing the static SPA and API alongside PostgreSQL and scheduled backups.
The API applies EF migrations during startup and runs Wolverine jobs in process.
Start each festival with a fresh database on the standard `db-data` volume.
An existing volume retains its contents. For installations where the API owns a
PostgreSQL superuser account, [move to a restricted owner](deployment/backups.md#move-an-older-installation-to-a-restricted-database-owner) first.

## One-time setup

1. Install Docker with Compose, curl and the version of just in [mise.toml](../mise.toml).
   Use a Compose version that supports [overlay merge tags](https://docs.docker.com/reference/compose-file/merge/).
   Check out the release on the server.
   Make sure the container can read [the initialization script](../deploy/init-db.sql) (mode 0644).
   Create the external network once with `docker network create proxy`.
   Configure [HTTPS and routing](deployment/proxy.md).
2. Prepare a private root `.env` from [.env.example](../.env.example) with mode 0600.
   Set `Database__User`, `Database__Name` and a new `Database__Password` before first startup.
   Use a dedicated role and database, for example `fanfan`. Reserve `postgres` for local administration.
   Generate each of the password, `Web__SecretKey` and `Altcha__HmacKey` separately
   with `openssl rand -hex 32`. Set `Web__PublicUrl` to the public HTTPS origin with a trailing slash.
   Set a real `Push__Subscriber` email. Configure [mail and login](../backend/CONFIGURATION.md#staging-and-production-checklist).
3. Set `IMAGE_TAG` to the verified [CI release tag](deployment/images.md).
   Authenticate Docker to GHCR if the packages are private.
4. Provision the private VAPID key at `secrets/private_key.pem`. For a new installation,
   generate it with `dotnet run --project backend/FanFan.Api --no-launch-profile -- generate-vapid "$PWD/secrets"`
   on a trusted machine. Transfer it securely. Give the API image user ownership (UID 1654
   in the pinned image) and mode 0600. Keep a protected copy. Replacing the key requires
   users to subscribe again.

For manual production Compose commands in this guide and the recovery script, export
the following in the deployment directory.

```sh
export COMPOSE_FILE=compose.yaml:deploy/compose.prod.yaml
export COMPOSE_PROFILES=ops
```

## Deploying

Run `just deploy`. It validates Compose, pulls the application and infrastructure images, checks production settings
and the mounted key with `doctor --production`, then starts the database and application.
It waits for `/api/debug/ready` before starting scheduled backups. The base file alone
runs the API doctor. Use the production overlay for server operations.
If startup fails, inspect `docker compose logs app db` before allowing traffic.
Check [public health](deployment/monitoring.md), [create an organizer](deployment/operations.md#create-an-organizer-and-manage-permissions)
and [set festival dates](deployment/operations.md#set-dates-for-a-festival-edition).
Verify email login, the [event stream](backend/jobs.md#live-updates) and a [backup restore](deployment/backups.md).
For subsequent releases, take a backup before applying schema changes.

## Upgrading from separate images

1. Keep the database volume and private key. The Compose service is now `app`.
   Rename any `API_PORT` override to `APP_PORT`. The default remains 8000. Set `IMAGE_PREFIX`
   to the full repository name without a service suffix, for example `ghcr.io/arutemu64/fanapp`.
   Use the verified tag from the new workflow. The production overlay uses `IMAGE_PREFIX:IMAGE_TAG`.
2. Keep `Web__PublicUrl` and remove `PUBLIC_SITE_URL`. Move any browser telemetry
   settings from CI variables to the server's `.env` using this mapping.

   | Previous build variable            | Deployment variable                |
   | ---------------------------------- | ---------------------------------- |
   | `PUBLIC_SENTRY_DSN`                | `Client__Sentry__Dsn`              |
   | `PUBLIC_SENTRY_ENVIRONMENT`        | `Client__Sentry__Environment`      |
   | `PUBLIC_SENTRY_TRACES_SAMPLE_RATE` | `Client__Sentry__TracesSampleRate` |
   | `PUBLIC_UMAMI_SCRIPT_URL`          | `Client__Umami__ScriptUrl`         |
   | `PUBLIC_UMAMI_WEBSITE_ID`          | `Client__Umami__WebsiteId`         |

3. During the cutover, block traffic, run `just deploy` and switch [the proxy](deployment/proxy.md)
   to a single upstream that preserves `/api`. Compose removes the former `api` and `frontend` containers.
   Check `/schedule` for HTML and `/api/schedule` for JSON before reopening traffic.
   To go back across this change, restore the previous Compose files, port variable, image tag and proxy
   configuration together. Follow the [database rollback guidance](deployment/operations.md#pinning-a-build-and-rolling-back).

## Reusing this for another event

Reuse the same image on different origins by changing `Web__PublicUrl` and
[public client settings](../backend/CONFIGURATION.md#browser-configuration) per installation.
Run `just deploy` after editing `.env`. Installed apps receive a worker update when the shell changes.
For different artwork, replace the [festival assets](../NOTICE.md#festival-branding-and-artwork),
publish the fork's image and set `IMAGE_PREFIX` to its lowercase GHCR repository name.
