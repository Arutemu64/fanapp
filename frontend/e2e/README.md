# Frontend E2E (Playwright)

End-to-end tests that drive the **real production build** in a browser with the
backend **mocked per test**. This is the tier that covers what Vitest cannot
(ADR-0011, node-only): SPA routing and guards, the service worker, offline / PWA
behaviour, and DOM interactions. Backend behaviour itself is already covered by
the `@pytest.mark.integration` suite, and the frontend↔backend contract by the
OpenAPI drift guards (`test_openapi_spec.py` + `frontend-check-api`) — so here we
mock, and keep these tests about the UI. See [docs/testing.md](../../docs/testing.md).

## Running

```sh
just frontend-e2e        # headless
just frontend-e2e-ui     # Playwright UI, for debugging a spec (local)
```

Playwright builds the app and serves the adapter's `build/` directory with
`e2e/preview.config.ts`. The server serves `200.html` directly for precaching
and as the fallback for SPA routes. The offline navigation test enables the
service worker. The rest of the suite blocks it to keep requests visible to the
API mocks.

### A faster loop

The build alone is about a minute. While you're editing **specs** (not app code),
keep a server running in a second terminal and Playwright reuses it instead of
rebuilding (`reuseExistingServer` is on outside CI). Restart it after you change
app code, or the tests run against the stale build. Playwright applies
`webServer.env` only to a server it starts itself, so this command repeats those
overrides; without them the diagnostics test fails:

```sh
cd frontend && PUBLIC_SENTRY_DSN= \
	APP_VERSION=1.0.0 APP_BUILD=0123456789abcdef0123456789abcdef01234567 \
	pnpm build && pnpm preview --config e2e/preview.config.ts --host 127.0.0.1 --port 4173 --strictPort
```

Then narrow the run ([CLI flags](https://playwright.dev/docs/test-cli)):

```sh
cd frontend
pnpm e2e --last-failed                  # only what failed last time
pnpm e2e -x                             # stop at the first failure
pnpm e2e --only-changed=origin/main     # spec files changed since main
pnpm e2e --grep @critical               # one tag lane (@smoke, @critical, @a11y)
pnpm e2e --project=mobile-chromium      # one viewport instead of all of them
pnpm e2e specs/voting.spec.ts           # one file
```

**Browser:** the suite runs on the Chromium build the pinned `@playwright/test`
expects. CI uses the version-matched Playwright container image. On a fresh laptop, install it once
(and again after a Playwright bump,
since each version needs its own build):

```sh
pnpm --dir frontend exec playwright install chromium
```

## README gallery

`just readme-gallery` reuses this mock layer to re-capture the README screenshots
(`docs/assets/readme-gallery/*.webp`) and the hero (`docs/assets/readme-header.webp`).
It has its own config, `playwright.gallery.config.ts` (a 390×844 phone at 1.5×), and
its specs live in `e2e/gallery/`, outside `e2e/specs/`, so the test suite never
rewrites committed images. The demo programme in `e2e/gallery/data.ts` mirrors the
backend's demo seed.

The hero captures Home on a 1280px laptop and an iPhone 16 (with its safe-area
insets emulated over CDP) and frames both in `e2e/gallery/device-frames.html`. The
template takes its screenshots through a function
(`frameScreens({ desktop, phone, title })`, callable from the devtools console), so
it can frame any other pair of captures too.

## Writing a spec

Import from `../fixtures` (not `@playwright/test`) — it injects the mocked
backend as `api` and re-exports the persona/SSE helpers. The mock (and the SSE
double) is an auto fixture, installed on every test even if it never names `api`,
so no spec can reach a real backend by accident.

```ts
import type { GetVotingStatusOutput, ListVotingNominationsOutput } from '../fixtures';

import { expect, json, test } from '../fixtures';

test('closed voting shows the closed banner', async ({ page, api }) => {
	api.use({
		'GET /voting/status': json<GetVotingStatusOutput>({
			can_vote: false,
			status: 'disabled',
			voting_starts_at: null,
			voting_ends_at: null
		}),
		'GET /voting/nominations': json<ListVotingNominationsOutput>({ nominations: [] })
	});
	await page.goto('/voting');
	await expect(page.getByText('Голосование сейчас закрыто.')).toBeVisible();
});
```

See `specs/voting.spec.ts`, `specs/offline.spec.ts` and `specs/realtime.spec.ts`
for the closed/open, offline and SSE patterns respectively.

### How mocking works

- One catch-all route over `**/api/**` (`mocks/api.ts`). A registry maps
  `"<METHOD> <path>"` (path **without** `/api`, **with** the trailing slash the
  OpenAPI spec uses — `"GET /me"`) to a response. The keys are typed from the
  committed spec (`RouteKey`), so a typo, a wrong method or a removed route fails
  to compile; a path parameter takes the concrete value (`` `GET /users/${id}` ``).
- `mocks/defaults.ts` pre-mocks the **boot-critical** endpoints (`/me`,
  `/config`, `/debug/health`, `/schedule/`, …) as a logged-out guest. Every test
  starts from this baseline.
- `api.use({ … })` overrides or adds routes for one test; last write wins.
- **Type your bodies** with `json<SomeDto>({ … })`, importing the generated type
  from `../fixtures`, so a mock that drifts from the real contract fails to compile.
- **Mock an error with `problem(code, status, extensions)`**, not `json({ code })`: it
  answers like the backend (RFC 9457 problem details, `application/problem+json`),
  and `code` is checked against the spec's enum.
- An endpoint nobody mocked returns a **loud 404** and lands in `api.unmatched`.
  The `api` fixture fails the test at teardown if it isn't empty, so add the
  missing route; specs don't assert it themselves.
- The build runs with **Sentry off** (`webServer.env` in `playwright.config.ts`),
  whatever CI's repository variables or your `.env` set: its sampled traces would
  post to an `/api/…/envelope/` path the mock records as unmatched.
- The login captcha is off too, because the default mock answers
  `GET /auth/captcha-challenge` with `{ challenge: null }` — the same answer the
  real API gives when no `ALTCHA__HMAC_KEY` is set.
- **Never inline a large payload in a spec** — put reusable fixtures in `mocks/`.
- **Camera**: Chromium plays a file in `media/` as the camera (`scanner.spec.ts`).
  Encode a frame as a 4:2:0 MJPEG (`ffmpeg -i frame.png -frames:v 1 -pix_fmt yuvj420p -f mjpeg out.mjpeg`);
  any other chroma layout plays as a flat green frame. The launch flags force a new
  worker, so they go in a top-level `test.use`, one feed per spec file.

### Personas (auth)

The session is an HttpOnly cookie JS can't forge, so auth is faked by mocking
`/me`, not by a real login. `loggedInAs(overrides)` / `organizer()`
(`mocks/personas.ts`) return handlers you layer with `api.use(...)`. Flows that
must exercise the **real** cookie/login handshake belong in a full-stack run, not
here.

### Offline / network failure

The app's offline states are driven by failed requests and the reachability probe,
not `navigator.onLine`. **Simulate a dead network by aborting the reads** — a
mocked route still _fulfils_ under `context.setOffline(true)`, so aborting is what
actually reaches the offline path:

```ts
api.use({ 'GET /voting/nominations': (route) => route.abort() });
await page.goto('/voting');
await expect(page.getByText('Раздел доступен только онлайн')).toBeVisible();
```

For queued writes, wait for the initial data in `savedCache(page)` before
calling `await api.goOffline(page)`. WebKit can report network completion
before the app processes the response. A late successful read can bring the
app back online. The mock records and aborts
all matched requests, including background reads that could restore reachability.
Assert zero write attempts before calling `api.reconnect()`, then check
the request count and payload after recovery.

The installed app shell test enables the service worker, loads Home, and waits
for the worker to control the page. It then calls `context.setOffline(true)`
and opens the map through a fresh document navigation. API requests can still
be aborted independently to exercise the app's offline states.

### Realtime (SSE)

`EventSource` is replaced by a controllable double (`mocks/sse.ts`) — the app
never opens a live `/events` stream. Push an event and assert the UI reacts:

```ts
import { emitSse } from '../fixtures';
await emitSse(page, 'schedule_updated', {});
```

### Console errors (on by default)

Every test fails if the page logs a browser **console error** or throws an
**uncaught exception** — a silent `TypeError` in a handler or a bad reactive read
is a real regression even when the visible assertions still pass. The guard is an
auto fixture (`support/console.ts`), so there's nothing to opt into.

Browser network noise (`Failed to load resource` from an aborted or 404'd request —
how offline states and the loud-404 are driven) is ignored by default. When a test
_deliberately_ drives a path the app logs on, allow just that line — reference the
`consoleErrors` fixture and pass a tight pattern:

```ts
test('...', async ({ page, api, consoleErrors }) => {
	consoleErrors.allow(/Error fetching voting status/);
	// ...
});
```

### Accessibility (axe)

`accessibility.spec.ts` scans key screens with `@axe-core/playwright` in both the
light and dark theme and asserts zero WCAG 2.0/2.1/2.2 A/AA violations (2.2 brings
`target-size`). Use the `expectAccessible` fixture, which scans with the WCAG tags,
attaches the full axe results to the report, and fails on violations:

```ts
test('home is accessible', async ({ page, expectAccessible }) => {
	await page.goto('/');
	await expect(page.getByRole('heading', { level: 1, name: 'ФАН ФАН' })).toBeVisible();
	await expectAccessible();
});
```

It also fails on contrast axe **could not decide**: text over a gradient, a
background image or an overlapping element lands in axe's `incomplete`, not its
`violations`, so it would otherwise pass unseen. Glyph-only text and deliberately
invisible inputs (axe's `nonBmp`, `shortTextContent`, `equalRatio`) are not
contrast questions and are skipped. For text over a photo, check the contrast by
hand and list the region in `contrastCheckedByHand`; the test then notes it in the
report instead of failing. To narrow a scan, pass a builder from `makeAxeBuilder()`
with `.include(selector)` as `builder`.

Scan the settled page — wait for a real landmark first (or axe flags the boot
splash), and for entrance animations to finish (the home countdown fades in, so
the scans wait for its cells to reach full opacity, and emulate reduced motion).

### Tags (running a subset)

Specs carry tags via the describe details object, filtered with `--grep`:

- `@smoke` — the fastest boot/render checks (a PR-gate lane).
- `@critical` — core user journeys that must never break (boot, voting, casting a
  vote, notifications, realtime, offline, the auth gate).
- `@a11y` — the axe scans.

```sh
pnpm e2e --grep @smoke                 # quick gate
pnpm e2e --grep @critical              # core journeys
pnpm e2e --grep-invert @a11y           # everything but the a11y scans
```

### Devices

On pull requests, every test runs on mobile Chromium. Use these tags to
cover risks specific to other projects. Tags on a suite apply to every test
in it.

- `@desktop` adds a wide layout, pointer or keyboard check. The desktop
  project also includes `@smoke` and `@a11y` in its four matching spec files.
- `@webkit` adds an iPhone check. Use it for browser behavior such as focus,
  back navigation, offline storage, file pickers and critical journeys such
  as signing in and casting a vote. Keep API-only variations on mobile Chromium.

To inspect the PR selection locally with both browsers installed, run
`GITHUB_EVENT_NAME=pull_request pnpm e2e --list`. CI uploads separate
`playwright-report-chromium` and `playwright-report-webkit` artifacts.

Local runs, pushes to main, release tags and manual CI runs use the full matrix.

Every spec runs on `mobile-chromium` (Pixel 7). The `desktop-chromium` project
runs the smoke, native-feel, notifications and accessibility specs to exercise
the wide layout. Run one while iterating with
`pnpm e2e --project=mobile-chromium`.

A third project, `mobile-webkit` (iPhone 14, iOS Safari), runs **wherever WebKit is
installed** — the engine that matters most for this mobile-first audience and the
one Chromium can't stand in for. WebKit is opt-in (no hook installs it), so install it once with
`just frontend-e2e-install-webkit` (re-run after a Playwright bump); from then on
`pnpm e2e` picks it up, and `just frontend-e2e-webkit` runs it alone. Without it the
project is skipped locally. CI includes WebKit in its image and always runs it.

### Screenshots (seeing a change, not just asserting it)

A failing test auto-captures a screenshot (`screenshot: 'only-on-failure'`),
embedded in the HTML report. To _look_ at a state on purpose — the fastest way to
verify a UI change in a headless session — screenshot it and read the PNG back:

```ts
await page.goto('/voting');
await page.screenshot({ path: 'test-results/voting.png', fullPage: true });
// then Read test-results/voting.png to inspect it
```

## Layout

```text
e2e/
  fixtures.ts        # test/expect + api / consoleErrors / makeAxeBuilder fixtures — import from here
  mocks/
    api.ts           # ApiMock: catch-all route registry + json() / problem() helpers
    defaults.ts      # baseline (guest) boot handlers
    personas.ts      # loggedInAs() / organizer() / user()
    sse.ts           # EventSource double + emitSse()
  support/
    axe.ts           # WCAG-scoped AxeBuilder factory
    console.ts       # console-error / pageerror guard (auto fixture)
  specs/             # *.spec.ts live here
  tsconfig.json
```
