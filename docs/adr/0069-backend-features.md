# ADR-0069: Organize the API by feature

- **Status:** Accepted
- **Date:** 2026-12-27
- **Supersedes:** [0002](0002-hexagonal-ddd-layering.md), [0003](0003-persistence-gateways-over-repositories.md), [0005](0005-ports-as-protocol-with-explicit-adapter-subclassing.md) and the layering rules in [0052](0052-selective-ports-and-domain-models.md)

## Context

After [adopting ASP.NET Core](0064-aspnet-deployment.md), a typical feature
can use built-in request binding, dependency injection and EF transactions.
A gateway and interface per table would repeat that API and make a request
harder to follow.

## Decision

Keep endpoints, DTOs, services and job handlers together by feature.
Inject concrete services and the EF context directly. Introduce an interface
when a feature needs a real alternative, such as a test double for a provider.
Keep domain models for behavior and invariants.

## Consequences

Services depend on EF. Test database behavior against PostgreSQL.
[Dependency tests](../../backend/FanFan.Tests/Architecture/FeatureDependencyTests.cs)
catch cycles in feature constructors and handler parameters.
