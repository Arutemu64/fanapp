# ADR-0068: Record decisions with lasting consequences

- **Status:** Accepted
- **Date:** 2026-12-27
- **Supersedes:** [ADR-0001](0001-record-architecture-decisions.md) on when to write an ADR

## Context

Recording every added package obscures decisions that future contributors
need to understand. Package names and versions already live in manifests.

## Decision

Write an ADR for choices that change system boundaries, public contracts,
security, reliability, data integrity or deployment in a significant way.
Also record hard-to-reverse decisions and contested trade-offs worth revisiting.
Explain routine dependency and tooling choices in the PR.

## Consequences

Reviewers judge significance by the cost of changing course. Changing database engines
requires a record. A replaceable lint or link checker usually does not.
Keep the numbered history and link superseded decisions to their replacements.
