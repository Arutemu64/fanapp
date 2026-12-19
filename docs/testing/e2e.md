# Frontend E2E (Playwright)

[Testing guide](../testing.md) · [All tasks](../README.md)

A third frontend tier, run with `just frontend-e2e` (`pnpm --dir frontend e2e`).
Specs live in `frontend/e2e/`; the how-to for **writing** one is
[frontend/e2e/README.md](../../frontend/e2e/README.md) — this section is the _why_
and the boundaries.

**What it's for.** The surface Vitest can't reach (node-only, ADR-0011): SPA
routing and guards, the service worker, offline / PWA behaviour, and real DOM
interaction. Playwright serves the adapter's production `build/` output so the
offline navigation test can install and exercise the worker. Other tests block
the worker to keep browser requests visible to Playwright's mocks. Abort mocked
API reads to exercise stale notices, online-only states, and queued logout.
Mocked routes can still fulfil requests under `context.setOffline`.

Two guards ride along on every spec: an **accessibility** scan
(`@axe-core/playwright`, WCAG 2.0/2.1/2.2 A/AA, light and dark theme) on key
screens, and a **console-error / uncaught-exception** guard that fails a test on a
silent browser error the visible assertions would miss. Specs are tagged
(`@smoke`, `@critical`, `@a11y`) for lane filtering. See the README for the
how-to. Full WCAG A/AA is enforced, contrast included — the suite drove the
muted-text and active-nav token fixes that got it there — and so is contrast axe
can't decide, which fails until a human checks it.

**Mocked, not full-stack — on purpose.** Each test mocks the backend over
`**/api/**` (typed off the generated hey-api types, so a drifted mock fails to compile).
Backend behaviour already has the
`@pytest.mark.integration` suite, and the frontend↔backend contract already has
the OpenAPI drift guards (`test_openapi_spec.py` + `frontend-check-api`). So the
E2E tier stays about the UI and mocks the rest: re-proving backend behaviour
through the browser would be slower and no more trustworthy than those guards.
Auth is faked by mocking
`/me` (the session cookie is HttpOnly and can't be forged in JS); a flow that
must prove the real login handshake or a persisted write belongs in a full-stack
run (boot the stack with `just run-infra` + the backend processes + `just
backend-seed-demo`), which is opt-in, not the default a session reaches for.

**Same Chromium everywhere.** Each Playwright version needs its own browser
builds ([docs](https://playwright.dev/docs/browsers)), so every environment runs
the build the pinned `@playwright/test` expects. CI uses the version-matched Playwright container image.
In a fresh local or web environment, install it explicitly with
`pnpm --dir frontend exec playwright install chromium`, and repeat after a
Playwright bump. The environment's preinstalled Chromium may not match our pin.

**iOS Safari.** Chromium can't stand in for WebKit, and the app is mobile-first
with an iPhone-heavy audience, so there is also a `mobile-webkit` (iPhone 14)
project. WebKit is opt-in outside CI, so the config runs it only where Playwright's
WebKit build for the pinned version is installed — `just
frontend-e2e-install-webkit` once (also in a web session), then `just frontend-e2e`
includes it. CI includes WebKit in its image and always runs it, so a missing browser there fails
the job instead of silently dropping the project.

**Required in CI.** On frontend PRs, pushes to main, release tags and manual
runs, `ci.yml` runs Chromium and WebKit in parallel. Each job builds the app,
uses two workers, retries failures once and uploads its own report. Both jobs
must pass for `CI success`.

Every frontend PR runs all mobile Chromium tests. Desktop Chromium covers
the shell, responsive layout, the notification bell and accessibility. Mobile
WebKit covers selected browser interactions and critical journeys. Pushes to
main, release tags and manual runs run the full device matrix. See the
[device selection guide](../../frontend/e2e/README.md#devices) for tags and
local commands.

Backend CI uses `uv sync --locked` and `uv run --locked` so stale lockfiles fail
without being rewritten ([uv lockfile semantics](https://docs.astral.sh/uv/concepts/projects/sync/)).
Gitleaks scans both the PR commit range (including secrets removed by later
commits) and the combined PR diff (to catch cross-commit matches before
squash-merge). Main pushes, release tags, and manual runs scan all history
reachable from the checked commit. The checkout fetches full history for these
scans. `.gitleaksignore` exempts historical false positives by their exact
finding fingerprint.
