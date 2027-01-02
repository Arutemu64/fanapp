# Frontend E2E (Playwright)

[Testing guide](../testing.md) · [All tasks](../README.md)

Run `just frontend-e2e` from the repository root. See the
[spec guide](../../frontend/e2e/README.md) for writing tests, mocks and device selection.

## Mocked browser tests

Playwright builds the client and serves `dist/` on port 4181. Use [the fixtures](../../frontend/e2e/README.md) to mock requests, exercise the router and check console errors. The production shell tests allow the worker. Other tests block it so mocks see requests. Abort mocked reads to test an unavailable API, since a route mock can respond even when the browser is offline.

Run the suite in Chromium and WebKit. Include both color schemes, large text, keyboard navigation and a direct link to each protected area you change. Review axe failures and any contrast it cannot establish. Run `just smoke` for the integrated HTTPS build.

## Live browser checks

These checks use a disposable API and database. They run separately from the mocked suite.

Set `Web__PublicUrl=http://127.0.0.1:15173/` and a non-empty `Altcha__HmacKey`
in the disposable stack's `.env`. Start `just backend-dev` from the repository
root. In another terminal, run the following from `frontend/`.

```sh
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
printf '%s\n' "$password" | docker compose exec -T app dotnet FanFan.Api.dll users create StageAdmin stageadmin@example.org --role organizer
docker compose exec -T app dotnet FanFan.Api.dll permissions grant StageAdmin schedule:setup
docker compose exec -T app dotnet FanFan.Api.dll permissions grant StageAdmin schedule:manage
printf '%s\n' "$password" | node backend/check-schedule.mjs http://127.0.0.1:15173
unset password
```
