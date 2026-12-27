# ADR-0052: Selective ports and domain models

- **Status:** Accepted. Keep selective abstractions and domain models. [ADR-0069](0069-backend-features.md) replaces the layer and gateway rules.
- **Date:** 2026-12-10
- **Deciders:** Project maintainers

## Context

A port for each PostgreSQL gateway and in-process helper duplicated type
signatures and dependency injection bindings. Several tables also had domain
dataclasses that only copied storage fields. Testing those paths with gateway
stubs skipped the database behavior they depended on.

## Decision

Keep Protocol ports for external integrations and collaborators with multiple
implementations or meaningful test doubles. Each adapter and fake explicitly
subclasses its port. Inject concrete PostgreSQL gateways, transaction and
expiring-state collaborators, and deterministic in-process helpers through
Dishka. Their application-facing methods accept and return domain types, DTOs,
or scalars. Keep the ORM, SQLAlchemy, transport frameworks, and vendor adapters
behind the import boundary enforced by `just backend-import-lint`.

Use domain models for behavior, invariants, and domain events. Persist
straightforward CRUD records through gateway methods that take typed fields
or DTOs. Exercise concrete persistence with rollback-isolated PostgreSQL
integration tests and fake external ports there when needed.

Read the current user without a write lock for authentication and permission
checks. Request a row lock explicitly when the use case loads a user to mutate
and save, or must serialize a credential, identity, or permission operation.

This supersedes the universal port requirement in [ADR-0002](0002-hexagonal-ddd-layering.md)
and the gateway port requirement in [ADR-0003](0003-persistence-gateways-over-repositories.md).
[ADR-0005](0005-ports-as-protocol-with-explicit-adapter-subclassing.md) applies to retained ports.

## Consequences

Gateways can evolve their signatures in one place. Database-backed flows need
PostgreSQL to test. A concrete collaborator can gain a port when a second
implementation or a meaningful test double warrants one. The HTTP contract,
schema, NATS subjects, and deployment topology are preserved.

## References

- Vlad Khononov, [Learning Domain-Driven Design](https://www.oreilly.com/library/view/learning-domain-driven-design/9781098100124/), chapters 5 and 6 on transaction scripts and domain models.
- Harry Percival and Bob Gregory, [Architecture Patterns with Python, epilogue](https://www.cosmicpython.com/book/epilogue_1_how_to_get_there_from_here.html), on applying patterns where they pay for themselves.
- John Ousterhout, [A Philosophy of Software Design](https://web.stanford.edu/~ouster/cgi-bin/aposd.php), on deep modules and keeping interfaces small.
- PostgreSQL, [Explicit Locking](https://www.postgresql.org/docs/current/explicit-locking.html#LOCKING-ROWS), on row-level lock modes.
