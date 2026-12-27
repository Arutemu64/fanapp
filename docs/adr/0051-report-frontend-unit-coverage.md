# ADR-0051: Report frontend unit coverage

- **Status:** Accepted
- **Date:** 2026-11-30

## Context

Vitest exercises frontend logic in Node. Playwright covers browser behavior,
including routing and the installed service worker. Coverage can reveal
untested branches in the logic that Vitest owns. [Frontend testing guide](../testing/frontend.md)

## Decision

Use Vitest's V8 provider for local coverage and the existing frontend CI test
step. Include TypeScript logic files even when the suite never imports them.
Publish line and branch totals and an HTML report through GitHub Actions.
Pin the provider to the Vitest version and update them together.
[Vitest coverage guide](https://vitest.dev/guide/coverage)

## Consequences

Reviewers can use uncovered lines and branches to decide where to improve tests.
CI uses test results for pass or fail and applies no coverage threshold. The
report measures the scope of the Vitest suite, including rune modules and route
helpers. [Coverage commands](../testing/frontend.md#frontend-unit-coverage)

## Alternatives considered

- **Coverage from Playwright.** Its native collection runs on Chromium, and the
  app also runs journeys on WebKit. Generating an E2E coverage report would
  require a separate collection and reporting setup. [Playwright Coverage API](https://playwright.dev/docs/api/class-coverage)
- **A minimum percentage.** The report gives us a baseline and makes individual
  gaps visible. A threshold would add a merge gate before we have that baseline.
