# ADR-0072: Use Vue for the client and offline shell

- **Status:** Accepted
- **Date:** 2026-12-31
- **Deciders:** Project maintainers

## Context

The Vue migration targets a fresh deployment. Fanapp already renders
on the client ([ADR-0007](0007-client-rendered-spa-frontend.md)). ASP.NET Core serves the
bundle and injects public settings ([ADR-0071](0071-bundled-spa.md)). A second server or a
shared router between frameworks would add deployment work without helping the cutover.

## Decision

Use Vue 3 single-file components with `<script setup lang="ts">`. Routes compose features.
Use [Pinia setup stores](https://pinia.vuejs.org/core-concepts/#setup-stores) for session
and tab history. Each app owns its stores so the router and components share one session.
Clear account state when the identity changes. Keep server data and offline writes in
TanStack Query, shareable filters in the URL and local UI state in refs and computed values.

| Replace                                       | Vue choice                                                                                                                                                                                                                                                      |
| --------------------------------------------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| SvelteKit, static adapter, Vite integration   | [Vue tooling](https://vuejs.org/guide/scaling-up/tooling.html), `@vitejs/plugin-vue` and [Vue Router](https://router.vuejs.org/guide/essentials/history-mode.html) with HTML5 history, lazy routes and typed permission metadata                                |
| Svelte Query and persistence adapter          | [Hey API](https://heyapi.dev/docs/openapi/typescript/plugins/tanstack-query) with `@tanstack/vue-query` and matching [`@tanstack/query-persist-client-core`](https://www.npmjs.com/package/@tanstack/query-persist-client-core) over `idb-keyval`               |
| Runed                                         | Vue `watch` and [`@vueuse/core`](https://vueuse.org/functions.html)                                                                                                                                                                                             |
| Bits UI, shadcn-svelte, Svelte Sonner, Lucide | [shadcn-vue](https://www.shadcn-vue.com/docs/installation/vite), `reka-ui`, `vue-sonner`, `@lucide/vue`                                                                                                                                                         |
| mdsvex, enhanced images                       | [`unplugin-vue-markdown`](https://github.com/unplugin/unplugin-vue-markdown) for guide frontmatter and components, `vite-imagetools` for responsive images                                                                                                      |
| Kit worker manifest and updates               | [`vite-plugin-pwa` with `injectManifest`](https://vite-pwa-org.netlify.app/guide/inject-manifest.html), custom Workbox worker and explicit registration                                                                                                         |
| Kit telemetry and diagnostics                 | `@sentry/vue`, `@sentry/vite-plugin` for [source maps](https://docs.sentry.io/platforms/javascript/guides/vue/sourcemaps/uploading/vite/), browser Vue DevTools                                                                                                 |
| Svelte checks, lint and formatting            | `vue-tsc --build` across split `tsconfig` projects, Oxlint, `eslint-plugin-vue` with [strict type-aware ESLint](0031-strict-type-aware-linting.md), built-in Prettier Vue support and [Vue Test Utils](https://test-utils.vuejs.org/) where mounting adds value |

Keep Tailwind, Paraglide's Vite plugin, Iconify, DiceBear, ALTCHA, UUIDv7, uqr, zxing-wasm,
PWA install, Vitest, Playwright and axe. Drop the Svelte-specific plugins.

## Consequences

Use `useIntervalFn` for clocks and cooldowns. Cancel `useDebounceFn` on Back, clear and route exit.
Use `useEventListener`, `useDocumentVisibility` and `useIntersectionObserver` for lifecycle cleanup.
Keep the [API health probe](../offline/network.md) authoritative for connectivity. Browser online
events only prompt a check.

Preserve the [hosting contract](../../backend/FanFan.Api/Bootstrap/SpaHosting.cs) for `200.html`,
`service-worker.js`, `/_app/immutable` and the runtime shell revision. Precache offline chunks
and scanner WASM. Bypass API requests. Give Vue its own storage keys, IndexedDB and cache names.
The [worker](../offline/worker.md) and [write queue](../offline/writes.md) still need to survive
future Vue releases. No Svelte data conversion or replay is required.
