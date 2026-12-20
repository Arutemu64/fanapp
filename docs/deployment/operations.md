# Operations

Use the [production Compose settings](../deployment.md#one-time-setup).
The API runs [Wolverine jobs](../../backend/README.md#background-jobs-and-live-events).
Inspect `docker compose logs api` for retries. Trigger a configured import with
`docker compose exec api dotnet FanFan.Api.dll sync tcloud` or substitute `cosplay2`.

## Creating a user

Follow [organizer creation and permissions](../../backend/README.md#create-an-organizer-and-manage-permissions).
Use standard input for passwords. Check grants before giving access.

## Pinning a build, and rolling back

Record the current `IMAGE_TAG` and a verified [backup](backups.md). To roll back a
compatible release, restore the previous tag and run `just deploy`. If migrations
changed the schema incompatibly, block writes and restore the corresponding
database before starting the older API. Reconcile later writes before reopening.
