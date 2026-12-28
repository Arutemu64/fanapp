# ADR-0071: Serve the static SPA and API from one ASP.NET Core image

- **Status:** Accepted
- **Date:** 2026-12-28
- **Deciders:** Project maintainer

## Context

We deploy both application components together. Separate images require
matching tags. Compiling public URLs and browser telemetry settings into the
SPA also ties each build to a specific installation.

## Decision

Keep the client rendering from [ADR-0007](0007-client-rendered-spa-frontend.md).
Replace its NGINX host and build-time public configuration. Copy the static
bundle into the ASP.NET Core runtime image after publish. Use [static file
middleware](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/static-files?view=aspnetcore-11.0)
for these files. Route `/api` separately so an unknown API path cannot return HTML.

Render the public origin and browser telemetry settings into the shell at
startup. Link the [Workbox revision](https://developer.chrome.com/docs/workbox/modules/workbox-precaching)
of the cached shell to its contents. Keep mutable festival data in `/api/config`.

## Consequences

One verified image runs across installations with the same branding. Startup
needs no extra browser request for telemetry. Each deployment restarts the
API, even for a UI-only fix. New visitors need the host to be running.
Existing clients can open the cached shell during restarts and may still
call the API from an older build. Preserve API compatibility across updates.
