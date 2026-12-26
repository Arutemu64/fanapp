# ADR-0067: Report backend coverage in CI

- **Status:** Proposed
- **Date:** 2026-12-26
- **Deciders:** FanFan maintainers

## Context

The backend runs one xUnit test project on Microsoft.Testing.Platform.
Reviewers need to see which API paths the suite exercises.

## Decision

Collect Cobertura XML during the existing CI test run with the
[Microsoft coverage extension](https://learn.microsoft.com/en-us/dotnet/core/testing/microsoft-testing-platform-code-coverage).
Publish the API rates and the report without percentage thresholds.

## Consequences

Instrumentation adds work to CI. Local coverage stays opt-in.
Coverage shows which code ran. Reviewers still need to check the assertions.
