---
name: fanfan-documentation
description: Review or update Fanapp guides, runbooks, README files and architecture decisions. Use for documentation accompanying code changes.
---

# Fanapp documentation

1. Identify the reader, task and expected outcome from the request and [guide index](../../../docs/README.md). Proceed with reviews, routine corrections and documentation that accompanies code changes. Discuss redesigns when the choice affects users or requires a project decision.
2. Follow [Fanapp's rules](../../../AGENTS.md). Check commands, paths and examples against the checkout. For version-sensitive behavior, consult current official sources and cite them. Keep secrets and personal data out of examples.
3. Put the procedure in the guide that owns it. Link to it from other entry points. Keep prerequisites, side effects, failure handling and verification beside operational steps. Use the [ADR policy](../../../docs/adr/README.md) for architectural decisions.
4. Apply the [verification matrix](../../../docs/testing.md#verification-matrix). Exercise destructive procedures only with disposable fixtures. Report what you checked and any missing evidence.
