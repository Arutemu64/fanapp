# Frontend

[Testing guide](../testing.md) · [All tasks](../README.md)

Run `just frontend-check` for type-aware ESLint, Prettier and vue-tsc. Run `just frontend-test` for Vitest. The [Vite configuration](../../frontend/vite.config.ts) also configures the test runner.

## What to test here

Keep unit tests beside pure logic, composables, stores and services as `*.test.ts`. Create a fresh Pinia instance and QueryClient for each account scenario. Dispose listeners, stores, timers and caches after the test. Use memory history for router decisions and [Playwright](e2e.md) for real page loads, focus, camera, storage, accessibility and offline reloads.

Use `// @vitest-environment jsdom` only in files that need a DOM, such as [the search route tests](../../frontend/src/lib/composables/useSearchInput.test.ts). Other unit tests run in Node.

## Frontend unit coverage

`just frontend-test-cov` produces a V8 summary and an HTML report in `frontend/coverage/`. CI uploads the report and publishes line and branch totals. It measures TypeScript logic, excluding generated files, test helpers and declarations. Browser journeys and Vue templates are outside this metric.
