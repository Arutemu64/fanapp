# Monitoring and error reporting

[Deployment guide](../deployment.md) · [All tasks](../README.md)

Use the [production Compose settings](../deployment.md#one-time-setup) for server commands.

## Monitoring

Two layers watch health, and they catch different failures — keep both:

- **Container healthchecks** include a worker check for a PostgreSQL heartbeat
  within 45 seconds. The frontend NGINX container
  probes its own `/healthz` (a dedicated `return 200`, `access_log off` location
  in [`nginx.conf`](../../frontend/nginx.conf)); the backing services and API carry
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
[`compose.yaml`](../../compose.yaml)), so the SPA keeps serving while the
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
