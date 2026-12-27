# ADR-0057: Validate deployment configuration in the target image

- **Status:** Accepted
- **Date:** 2026-12-14

## Context

A host-side validation can pass even when the API container cannot read its
mounted key. Starting the API before validation risks applying migrations with
an incomplete configuration.

## Decision

Validate Compose, pull the release and run `doctor --production` as a one-off
API container with its normal environment, user and mounts. Skip dependencies
so a failed check leaves migrations and service replacement pending.
[Deployment](../deployment.md#deploying) starts the API only after this check.

## Consequences

Deployments need a target image containing the check. Rolling back to an older
image requires its matching deployment recipe. The check can verify the server
copy of public settings, but CI still owns the values baked into the SPA.
Health checks and external monitoring remain necessary for service availability.
