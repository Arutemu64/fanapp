# Monitoring

Check `/healthz` on the frontend and `/api/debug/health` through the public proxy.
The API returns HTTP 503 when its health checks fail. Check `/api/config` and
the handshake and heartbeats on `curl -N https://your-domain.example/api/events`.
Inspect `docker compose ps` and `docker compose logs api db pgbackup` using the
[production settings](../deployment.md#one-time-setup). Verify backup freshness separately.

Set `Sentry__Dsn` at runtime for API errors and `PUBLIC_SENTRY_DSN` when building
the frontend. Keep webhook tokens, login codes and personal data out of reports.
