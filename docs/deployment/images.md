# Publishing images

[Deployment guide](../deployment.md) · [All tasks](../README.md)

## CI image publishing

[CI](../../.github/workflows/ci.yml) builds the combined image for relevant changes on pull requests.
The backend job starts the development API and database with temporary credentials.
Main pushes, `v*` tags and manual runs run both application suites. A manual run on
another branch only validates it.

After `CI success`, the publish job builds one image from the root [Dockerfile](../../Dockerfile).
It passes the version, commit SHA and optional Sentry source map settings. Only
this job has `packages: write`. The release job pulls the image tagged with
the commit, run ID and attempt. It runs the [smoke test](#test-a-production-build)
before recording `IMAGE_TAG` in the job summary. Use this verified tag for deployment.

## Test a production build

Use a local Docker engine with Compose, Bash, curl, OpenSSL and the pinned
.NET and frontend tools. From the repository root, run the following.

```sh
just frontend-install
pnpm --dir frontend exec playwright install chromium
just smoke
```

[The smoke script](../../scripts/smoke.sh) builds a local production image.
To exercise a published image instead, authenticate to GHCR and run
`bash scripts/smoke.sh ghcr.io/arutemu64/fanapp "$IMAGE_TAG"` with the desired tag.

Each run creates a private temporary directory, synthetic credentials, a fresh
database and a project-local [Caddy proxy](../../deploy/compose.smoke.yaml).
Only the loopback HTTPS port is published. The script runs production preflight,
waits for readiness and creates a visitor. Chromium checks the shell, a compiled
script, public configuration and password login over HTTPS. The browser blocks
third-party requests and accepts the proxy's local certificate. Chromium also
opens the map offline. The script changes a public setting, restarts the same
image and verifies that the worker changed. It then takes a dump and
[verifies the restore](backups.md#verify-a-backup-periodically).
The check fails if the restored database lacks the visitor's email.
It removes the temporary project and its volumes on exit.

Check actual email delivery, public TLS, event streaming and scheduled backup
freshness separately on the deployment.
