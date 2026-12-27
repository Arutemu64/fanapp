# Frontend E2E (Playwright)

[Testing guide](../testing.md) · [All tasks](../README.md)

Run `just frontend-e2e` from the repository root. See the
[spec guide](../../frontend/e2e/README.md) for writing tests, mocks and device selection.

## Mocked browser tests

Use Playwright for routing, guards, service workers, offline behavior and DOM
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

Each test mocks the backend over
`**/api/**` (typed off the generated hey-api types, so a drifted mock fails to compile).
Run `just backend-test` for API integration and OpenAPI compatibility tests.
For live browser checks, follow the [login and schedule walkthrough](#live-browser-checks).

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

## Live browser checks

These checks use a disposable API and database. They run separately from the mocked suite.

Set `Web__PublicUrl=http://127.0.0.1:15173/` and a non-empty `Altcha__HmacKey`
in the disposable stack's `.env`. Start `just backend-dev` from the repository
root. In another terminal, run the following from `frontend/`.

```sh
PUBLIC_SITE_URL=http://127.0.0.1:15173 \
VITE_API_PROXY_TARGET=http://127.0.0.1:8000 \
pnpm dev --host 127.0.0.1 --port 15173 --strictPort
```

Open the home page in a fresh browser profile. Check that the network response
for `/api/config` has status 200 and includes `deployment.timezone`.

For an unmocked browser test, capture the isolated Development API log in
a private temporary file while the test runs. With frontend dependencies and
Playwright Chromium installed, run the following from `backend`.
Pass a Chromium executable path as the third argument to use system Chromium.

```sh
node check-login.mjs http://127.0.0.1:15173 /path/to/development.log
```

The script uses the latest logged code. Run it alone. It provisions a synthetic
account, logs in by code, sets a password, signs in from a new browser context
and checks logout. Discard the temporary log after testing.

### Check live schedule updates

Use a fresh disposable stack with an empty programme and the frontend
running as above. The check imports the template, skips and restores an
event and sets the opening as current. A second browser session watches
the visitor page throughout. The test leaves this programme in the database.

From the repository root in Bash, create a synthetic organizer and run the check.
Append a Chromium executable path to the Node command for system Chromium.

```sh
password=$(openssl rand -hex 18)
printf '%s\n' "$password" | docker compose exec -T api dotnet FanFan.Api.dll users create StageAdmin stageadmin@example.org --role organizer
docker compose exec -T api dotnet FanFan.Api.dll permissions grant StageAdmin schedule:setup
docker compose exec -T api dotnet FanFan.Api.dll permissions grant StageAdmin schedule:manage
printf '%s\n' "$password" | node backend/check-schedule.mjs http://127.0.0.1:15173
unset password
```
