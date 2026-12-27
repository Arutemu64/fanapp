# ADR-0066: Record automated changes without user accounts

- **Status:** Accepted
- **Date:** 2026-12-21
- **Deciders:** FanFan maintainers

## Context

[ADR-0010](0010-http-triggered-background-jobs.md) and
[ADR-0048](0048-festengine-drives-the-stage-over-standard-webhooks.md)
assigned automation to seeded users. Both appeared in organizer lists and
broadcast audiences. Scheduled and CLI runs have no requesting user. FestEngine still needs a way to identify its
own moves after a human editor deletes their account.

## Decision

Replace the account portions of those decisions. Keep the requesting user's
ID for HTTP syncs and leave it null for CLI and scheduled runs. Store
`User` or `FestEngine` on each schedule change independently of its nullable
editor ID. Keep webhook verification and the shared schedule editor.
Users with `settings:manage` can pause FestEngine updates at runtime.

## Consequences

FestEngine can only undo its own moves. Its edits skip editor alerts and
keep their label in history. A schedule mailing can be traced through
`ScheduleChange.MailingId`. Use the [run trigger](../backend/persistence.md#sync-run-history)
when available to distinguish unattended runs from runs by a deleted user.
