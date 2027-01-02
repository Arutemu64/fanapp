# Browser tests

Run `just frontend-e2e` from the repository root or `pnpm e2e schedule` here in the frontend package to select specs. Playwright builds the app once and starts Vite preview. Use role and Russian accessible name to locate controls.

## Devices

The full suite runs in mobile Chromium and WebKit. Desktop Chromium covers Home, notifications, navigation, accessibility and startup recovery. Select one with `pnpm e2e --project=desktop-chromium`. Run `just readme-gallery` separately to refresh the documentation images.

## Fixtures

Use `browser.ts` for the console error guard and `guestApi` for simple API mocks. Use `fixtures.ts` for typed route handlers, personas, event streams and axe scans. Keep intentional console exceptions specific to the test. Use production service workers only in dedicated contexts. See [the testing guide](../../docs/testing/e2e.md) for live checks.
