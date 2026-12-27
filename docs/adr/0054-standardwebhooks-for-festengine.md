# ADR-0054 — Use standardwebhooks for FestEngine verification

- **Status:** Superseded by [ADR-0062](0062-dotnet-infrastructure.md)
- **Date** 2026-12-12

## Context

[ADR-0048](0048-festengine-drives-the-stage-over-standard-webhooks.md) introduced
a local implementation of signing, key decoding, signature rotation and timestamp
checks. The [official Python library](https://pypi.org/project/standardwebhooks/1.4.2/)
can now verify raw bytes without parsing the payload a second time.

## Decision

Use `Webhook.verify(..., json_parse=False)` for the shared-secret protocol.
Keep FastAPI payload validation, integer timestamps and the 60-second stage cue
rule in Fanapp. A missing or invalid secret, a failed signature check or a
timestamp outside the five-minute window returns 404.

## Consequences

The dependency owns the cryptographic protocol. Shared-secret verification
requires no asymmetric cryptography extra. Route tests cover key rotation,
body edits, timestamp skew and the distinction between stale and unsigned cues.
