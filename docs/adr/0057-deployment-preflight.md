# ADR-0057: Validate deployment configuration in the target image

- **Status:** Proposed
- **Date:** 2026-12-14

## Context

The server runs published images and may have neither Python nor the application
source installed. Compose could start a production deployment in development
mode, pass backend credentials to nginx and run migrations before the new API
found a configuration error. A host-side key check could pass even when the
container user could not read the private key.

## Decision

Force production mode for the API and worker in the production overlay. After
[validating Compose](https://docs.docker.com/reference/cli/docker/compose/config/)
and pulling images, run the configuration check as a one-off API container with
its normal environment, user and mounts. Skip dependencies so a failed check
leaves migrations and service replacement pending.

Give migrations only database variables. Give the development frontend explicit
public settings and development options. The published frontend serves static
files and needs no application environment.

Use two existing transitive packages directly. Cryptography derives the public
VAPID key from the existing private key. Croniter checks schedules with the
same parser the worker uses.

## Consequences

Deployments need a target image containing the check. Rolling back to an older
image requires its matching deployment recipe. The check can verify the server
copy of public settings, but CI still owns the values baked into the SPA.
Health checks and external monitoring remain necessary for service availability.
