# Testing Guidelines

## Verification matrix

Run the applicable rows from the repository root. Combine rows for changes across layers.
The backend and frontend check recipes run static checks. Run tests separately.
Report any checks you could not run and why.

| Change                               | Local verification                                                                                    | Additional requirements                                                                                                                                       |
| ------------------------------------ | ----------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| ASP.NET Core                         | `just backend-check` and `just backend-test`                                                          | Start Docker for PostgreSQL integration tests.                                                                                                                |
| Database behavior                    | Backend checks plus `just backend-test`                                                               | Requires Docker. For migrations, also run `just backend-check-migrations`.                                                                                    |
| API contract                         | Run `just frontend-generate-api`, review both artifacts and run backend and frontend checks and tests | `just frontend-check-api` regenerates the client and reports staged, unstaged and untracked changes. Commit intended changes before verifying a clean result. |
| Frontend code                        | `just frontend-check` and `just frontend-test`                                                        | Inspect affected UI at mobile width. Run relevant Playwright scenarios for changed journeys with `just frontend-e2e`.                                         |
| Offline behavior                     | Frontend checks and tests plus [offline browser checks](testing/e2e.md)                               | Test a production build after an online visit. Check offline reads and reconnect behavior.                                                                    |
| Dockerfile                           | `just dockerfile-lint`                                                                                | Validate affected Compose configurations with disposable settings.                                                                                            |
| Repository scripts                   | `just test-dependencies`                                                                              | Run the relevant script tests with isolated fixtures.                                                                                                         |
| Markdown or YAML outside `frontend/` | `just root-lint`                                                                                      | Review examples and recipes against the checkout and `just --list`.                                                                                           |

For a bug or behavior with clear inputs and outputs, first reproduce the failure
in a test. Cover permissions, transitions, ordering, time calculations and parsing.
For copy, styling or a behavior-preserving refactor, use existing coverage and inspect
the result. Test configuration changes that can break silently.

[CI](../.github/workflows/ci.yml) selects jobs by changed paths on pull requests.
The backend job runs the full suite with Docker and checks the EF model. Frontend jobs run
Vitest with coverage, client regeneration and Playwright. Check which jobs actually ran.

For deployment changes, run [the production smoke test](deployment/images.md#test-a-production-build)
with `just smoke`. It uses Docker and Chromium. Run `just test-dependencies`
with Compose installed to exercise shell overrides in both overlays.

## Documentation checks

`just root-lint` includes `just docs-links`. [Lychee](https://github.com/lycheeverse/lychee)
checks local Markdown links and headings offline. CI runs it even on code-only
changes because moving a file can break a guide. Install it with `mise install lychee`.
For formatting errors, run `frontend/node_modules/.bin/prettier --write <path>`
on the reported files and rerun `just root-lint`.

## Secret scanning

Gitleaks scans both the PR commit range (including secrets removed by later
commits) and the combined PR diff (to catch cross-commit matches before
squash-merge). Main pushes, release tags, and manual runs scan all history
reachable from the checked commit. The checkout fetches full history for these
scans. `.gitleaksignore` exempts historical false positives by their exact
finding fingerprint.

## Test guides

- [Backend](testing/backend.md) covers the test runner, fixtures and HTTP tests.
- [Frontend](testing/frontend.md) covers Vitest, composables, stores and coverage.
- [Frontend E2E](testing/e2e.md) covers browser journeys, accessibility and offline tests.
