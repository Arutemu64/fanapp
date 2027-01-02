# Service worker and app shell

[Offline guide](../offline.md) · [All tasks](../README.md)

## Service worker & app shell

[Vite](../../frontend/vite.config.ts) injects the production asset list into [the Workbox worker](../../frontend/worker/service-worker.ts). The build copies the shell to `200.html`. The app image keeps that file and `service-worker.js` outside the static directory. ASP.NET Core substitutes the public settings, origin and shell revision. A configuration-only change must update the precached HTML.

Precache the shell, manifest, icons, offline route chunks, styles, fonts and scanner WASM. Cache immutable images on demand with expiry. Exclude API paths from navigation fallback. TanStack Query owns [offline data](persistence.md). Cache names use the `fanfan-vue-` prefix.

The HTML shell retries a failed entry or preloaded module once, then offers a focused reload action. The [update service](../../frontend/src/lib/services/updates.ts) checks on return to the foreground and every 15 minutes while visible and online. A waiting worker activates on navigation or from Profile. Preserve the requested destination across the controller change.

Use [pushDevice.ts](../../frontend/src/lib/services/pushDevice.ts) for enrollment. The worker handles push and [notification clicks](../../frontend/worker/notificationClick.ts). Keep browser permission, the local subscription and server enrollment distinct.

Test an installed production build with `just frontend-e2e`. Run `just smoke` for HTTPS, API fallbacks and configuration-only updates. Vite development mode does not register the worker.
