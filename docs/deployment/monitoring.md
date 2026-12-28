# Monitoring

Check the frontend at `/healthz` and the API through the public proxy.

- `/api/debug/health` checks process liveness. It stays healthy during a database outage.
- `/api/debug/ready` uses the API's database credentials to check the required festival
  settings row with a three-second timeout. Expect HTTP 200 and `{"status":"ready"}`.
  HTTP 503 means the application cannot serve that read. Check the database, role and migrations.
- Check that `/api/config` returns JSON with `deployment.timezone`. Cached configuration
  can remain available for one minute during an outage.

Check the handshake and heartbeats on `curl -N https://your-domain.example/api/events`.
Inspect `docker compose ps` and `docker compose logs app db pgbackup` using the
[production settings](../deployment.md#one-time-setup). Verify backup freshness separately.

Set `Sentry__Dsn` at runtime for API errors and `Client__Sentry__Dsn` for browser errors.
Verify that the browser project receives the source maps uploaded by CI. Keep webhook tokens, login codes and personal data out of reports.
