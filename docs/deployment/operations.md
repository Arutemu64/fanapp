# Operations

Use the [production Compose settings](../deployment.md#one-time-setup).
The API runs [Wolverine jobs](../backend/jobs.md).
Inspect `docker compose logs app` for retries. Trigger a configured import with
`docker compose exec app dotnet FanFan.Api.dll sync tcloud` or substitute `cosplay2`.

## Create an organizer and manage permissions

Start the API and wait for migrations. Run these commands from the repository
root in Bash. The `*` grant gives full access. Substitute a specific permission
for a limited role. Without `--password`, `users create` reads one
password line from standard input when `--password` is omitted. Choose 15 to
128 characters. Replace `organizer@example.org` with the organizer's own
sign-in address.

```sh
read -rs password
printf '%s\n' "$password" | docker compose exec -T app dotnet FanFan.Api.dll users create Organizer organizer@example.org --role organizer
unset password
docker compose exec -T app dotnet FanFan.Api.dll permissions grant Organizer "*"
docker compose exec -T app dotnet FanFan.Api.dll permissions list Organizer
```

Use `permissions revoke <username> <permission>` to remove a grant. Access
checks read the account's permissions on each request.

## Set dates for a festival edition

Use a session with `settings:manage` and include the
[client header](../api.md#browser-authentication) on writes. Check
`GET /settings` first. Send both dates in one `PATCH /settings` request
so the new start is checked against the new end. Include the UTC offset.
For example, the following request body sets an edition in Moscow.

```json
{
  "festivalStartsAt": "2028-04-08T10:00:00+03:00",
  "festivalEndsAt": "2028-04-08T20:00:00+03:00"
}
```

Expect HTTP 204 and verify the dates with `GET /config`. An end time at or
before the start is rejected. This update preserves quest rules, voting
times, stage settings and ticket role mappings. Review them separately
for each edition.

## Pinning a build, and rolling back

Record the current `IMAGE_TAG` and a verified [backup](backups.md). To roll back a
compatible release, restore the previous tag and run `just deploy`. If migrations
changed the schema incompatibly, block writes and restore the corresponding
database before starting the older API. Reconcile later writes before reopening.
