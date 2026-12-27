# Deployment

Deploy a single ASP.NET Core API alongside the frontend, PostgreSQL and scheduled backups.
The API applies EF migrations during startup and runs Wolverine jobs in process.
Start each festival with a fresh database on the standard `db-data` volume.
An existing volume retains its contents. This procedure assumes an empty installation.

## One-time setup

1. Install Docker with Compose v2, curl and just. Check out the release on the server.
   Create the external network once with `docker network create proxy`.
   Configure [HTTPS and routing](deployment/proxy.md).
2. Prepare a private root `.env` from [.env.example](../.env.example) with mode 0600.
   Set `Database__User`, `Database__Name` and a new `Database__Password` before first startup.
   Generate each of the password, `Web__SecretKey` and `Altcha__HmacKey` separately
   with `openssl rand -hex 32`. Set `Web__PublicUrl` to the public HTTPS origin with a trailing slash.
   Set a real `Push__Subscriber` email. Configure [mail and login](../backend/CONFIGURATION.md#staging-and-production-checklist).
3. Set `IMAGE_TAG` to the verified [CI release tag](deployment/images.md) shared by both images.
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
export COMPOSE_PROFILES=core,ops
```

## Deploying

Run `just deploy`. It validates Compose, pulls both images, checks production settings
and the mounted key with `doctor --production`, starts the stack and probes API health.
If startup fails, inspect `docker compose logs api db` before allowing traffic.
Check [public health](deployment/monitoring.md), [create an organizer](deployment/operations.md#create-an-organizer-and-manage-permissions)
and [set festival dates](deployment/operations.md#set-dates-for-a-festival-edition).
Verify email login, the [event stream](backend/jobs.md#live-updates) and a [backup restore](deployment/backups.md).
For subsequent releases, take a backup before applying schema changes.

## Reusing this for another event

Replace festival branding, set the frontend build variables in CI, and change the
GHCR repository names in [the production overlay](../deploy/compose.prod.yaml).
Publish both images from the fork. Set the public site URL at build time.
Changing the server environment does not rebuild static assets.
