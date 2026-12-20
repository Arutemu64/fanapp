# Publishing images

[Deployment guide](../deployment.md) · [All tasks](../README.md)

## CI image publishing

[`ci.yml`](../../.github/workflows/ci.yml) builds images for affected applications on PRs.
The backend job validates the production overlay and starts the development API and database with disposable credentials.
Main pushes, `v*` tags and manual runs run the full application suites. A manual
run on another branch only validates it. Only the publish job has
`packages: write`. It requires `CI success` and a main or `v*` ref.
Version tags also produce SemVer aliases. Use the verified build tag for
production because the two aliases can update independently.

Both image jobs lowercase their registry cache references so CI reads the cache
written by publishing. The images are rebuilt for publishing with production
build arguments and the Sentry upload secret.
