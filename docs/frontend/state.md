# Rendering, state and data loading

[Frontend guide](../frontend.md) · [All tasks](../README.md)

## 1. Client Rendering (SPA) & State Isolation

[main.ts](../../frontend/src/main.ts) creates one app, Pinia instance, router and query client. ASP.NET Core serves the [production shell](../adr/0071-bundled-spa.md). In development Vite proxies `/api` to `VITE_API_PROXY_TARGET`, which defaults to `http://localhost:8000`.

Use `<script setup lang="ts">` for components and destructure reactive props directly from `defineProps`. Keep local UI state in refs, derived values in computed properties and shareable filters in the URL. Use VueUse for timers, event listeners and browser capabilities. Keep identity in the [session store](../../frontend/src/lib/stores/session.ts). Call `storeToRefs` before destructuring reactive fields. Clear private data and queued writes on every identity change. Tab memory resets with the account.

## 2. Data loading and routing

Use [generated Vue Query options](../api.md#one-configured-client-one-query-cache). Public pages can render while identity is being checked. Restore saved reads and mutation defaults before requests resume. See [offline behavior](../offline.md).

Set `meta.tab` to the owning tab path for navigation highlighting and Back links. Staff routes inherit it from the tools layout. See [route metadata](https://router.vuejs.org/guide/advanced/meta).

Bind URL-backed debounced search fields to the `search` model from `useSearchInput`. Clearing commits immediately. Use `reset()` when replacing all filters in a single navigation. For component-local search state without URL history, use VueUse's `refDebounced`.

### Access Control (don't duplicate guards)

Declare protected pages in [the router](../../frontend/src/router/index.ts) and staff permissions in [tool metadata](../../frontend/src/router/tools.ts). Preserve the full return URL when redirecting guests. Validate the destination with `loginTarget`. An unknown identity while offline needs a retry, not a redirect to login.

[ToolsLayout](../../frontend/src/tools/ToolsLayout.vue) checks current permissions and config reactively, including while a tool is open. The API enforces access on every request.

### PWA shell & branding

Keep icons and the manifest in `public/`. Use the deployment placeholders in `index.html` for site URLs and public runtime settings. [Worker and shell updates](../offline/worker.md)

### Analytics (Umami)

Use typed events in [analytics.ts](../../frontend/src/lib/services/analytics.ts). Never send search terms, email addresses, account IDs or free text. Check page views on Back and Forward as well as ordinary navigation.
