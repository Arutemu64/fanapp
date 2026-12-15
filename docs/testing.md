# Testing Guidelines

## Verification matrix

Run the applicable rows from the repository root. Combine rows for changes across layers.
The backend and frontend check recipes run static checks. Run tests separately.
Report any checks you could not run and why.

| Change                               | Local verification                                                                                    | Additional requirements                                                                                                                                       |
| ------------------------------------ | ----------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Backend Python                       | `just backend-check` and `just backend-test`                                                          | Unit tests include configuration checks.                                                                                                                      |
| Database behavior                    | Backend checks plus `just backend-test-integration`                                                   | Requires Docker. For migrations, also run `just backend-check-migrations`.                                                                                    |
| API contract                         | Run `just frontend-generate-api`, review both artifacts and run backend and frontend checks and tests | `just frontend-check-api` regenerates the client and reports staged, unstaged and untracked changes. Commit intended changes before verifying a clean result. |
| Frontend code                        | `just frontend-check` and `just frontend-test`                                                        | Inspect affected UI at mobile width. Run relevant Playwright scenarios for changed journeys with `just frontend-e2e`.                                         |
| Offline behavior                     | Frontend checks and tests plus [offline browser checks](testing/e2e.md)                               | Test a production build after an online visit. Check offline reads and reconnect behavior.                                                                    |
| Dockerfile                           | `just dockerfile-lint`                                                                                | Validate affected Compose configurations with disposable settings.                                                                                            |
| Repository scripts                   | `just test-dependencies`                                                                              | Run the relevant script tests with isolated fixtures.                                                                                                         |
| Markdown or YAML outside `frontend/` | `just root-lint`                                                                                      | Check changed paths, links, anchors and recipes against the checkout and `just --list`.                                                                       |

For a bug or behavior with clear inputs and outputs, first reproduce the failure
in a test. Cover permissions, transitions, ordering, time calculations and parsing.
For copy, styling or a behavior-preserving refactor, use existing coverage and inspect
the result. Test configuration changes that can break silently.

[CI](../.github/workflows/ci.yml) selects jobs by changed paths on pull requests.
The backend job runs the full suite with coverage and Docker. Frontend jobs run
Vitest with coverage, client regeneration and Playwright. Check which jobs actually ran.

## Test guides

- [Backend](testing/backend.md) covers markers, fixtures, transaction isolation and HTTP tests. <a name="rules-at-a-glance"></a> <a name="two-layers"></a> <a name="coverage"></a> <a name="unit-tests--for-core"></a> <a name="drift-guards"></a> <a name="integration-tests--for-interactors"></a> <a name="shared-plumbing-fixtures"></a> <a name="what-is-real-and-what-is-faked"></a> <a name="test-doubles-subclass-what-they-stand-in-for"></a> <a name="test-isolation-rollback-per-test"></a> <a name="container-wiring-testsintegrationconftestpy"></a> <a name="http-tests--for-critical-paths"></a> <a name="fixtures"></a>
- [Frontend](testing/frontend.md) covers Vitest, rune modules and coverage. <a name="frontend"></a> <a name="what-to-test-here"></a> <a name="frontend-unit-coverage"></a> <a name="conventions"></a>
- [Frontend E2E](testing/e2e.md) covers browser journeys, accessibility and offline tests. <a name="frontend-e2e-playwright"></a>
