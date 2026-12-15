# Sizing and reverse proxy

[Deployment guide](../deployment.md) · [All tasks](../README.md)

Use the [production Compose settings](../deployment.md#one-time-setup) for server commands.

## Sizing and tuning for a small VPS

The Compose resource limits and database settings are budgeted for the smallest
target host — a **1-vCPU / 2 GB** VPS — and documented inline where they are set.
The shape of it:

- **Resource limits** (`deploy.resources.limits` in
  [`compose.yaml`](../../compose.yaml)) are sized so the steady-state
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
on **one origin**: [`deploy/Caddyfile.example`](../../deploy/Caddyfile.example) routes `/api*` to
the backend and everything else to the SvelteKit frontend. Because the API is
same-origin, the browser never makes a cross-origin request, so **no CORS config
is needed**.

The frontend is a static SPA (`adapter-static`, no SSR) served by NGINX, and it
calls the API with a **relative base** (`/api`),
which resolves against whatever origin serves the app. That keeps the bundle
domain-agnostic — the same build (and the prebuilt GHCR image) works on any
domain with no rebuild (see [frontend.md](../frontend.md)).

`just run-prod` exposes the apps on `127.0.0.1:3000` (frontend) and
`127.0.0.1:8000` (API); run Caddy with `deploy/Caddyfile.example` in front to reach them
on a single origin (e.g. `http://localhost`).

### Compression, and the SSE exception

`deploy/Caddyfile.example` enables `encode zstd gzip`. The win is the API: `GET
/schedule/` is unpaginated and runs to ~90 KiB, and every client refetches it on
each `schedule_updated` event, so compressing it takes ~88% off the heaviest
traffic on a venue's wifi. The frontend container serves its static assets
**uncompressed** ([`nginx.conf`](../../frontend/nginx.conf)) and leaves encoding to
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

[`deploy/Caddyfile.example`](../../deploy/Caddyfile.example) and the sections above assume Caddy
runs **on the host**, where its `reverse_proxy` targets (`127.0.0.1:3000` /
`:8000`) hit the loopback-published Compose ports directly. If instead you run a
**single global Caddy container** that fronts several independent stacks on the
VPS, that no longer holds: inside the container `127.0.0.1` is the container's
own loopback, so those targets get `connection refused`. `host.docker.internal`
does not rescue it either — it resolves to the host's _bridge_ IP, and the app
ports are bound to `127.0.0.1` only, a different interface (republishing them on
`0.0.0.0` to reach them would expose the frontend and API to the internet).

The fix is a shared Docker network. The **prod overlay**
([`deploy/compose.prod.yaml`](../../deploy/compose.prod.yaml)) joins `frontend` and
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
