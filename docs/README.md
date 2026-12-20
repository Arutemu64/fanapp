# Fanapp guides by task

Start with the [local quickstart](../README.md#getting-started). Use the
[glossary](../GLOSSARY.md) for product terms and the [verification matrix](testing.md#verification-matrix)
to choose checks for each change. Agents should read [project instructions](../AGENTS.md) first.

See the [ASP.NET Core walkthrough](../backend/README.md).

## Application changes

| Task                                   | Start here                                                                     | Related guidance                                                                                                                  |
| -------------------------------------- | ------------------------------------------------------------------------------ | --------------------------------------------------------------------------------------------------------------------------------- |
| Add a backend use case                 | [Common recipes](backend.md#common-task-recipes)                               | [Domain and authorization](../backend/README.md#authentication-and-accounts), [dependency injection](../backend/CONFIGURATION.md) |
| Change a database model                | [Persistence](backend/persistence.md)                                          | [EF Core migrations](backend/persistence.md), [integration tests](testing/backend.md)                                             |
| Change an endpoint                     | [API contract and generation](api.md)                                          | [Presentation](../backend/README.md#follow-a-request-through-the-code), [client queries](frontend/state.md)                       |
| Dispatch jobs or live updates          | [Events and SSE](../backend/README.md#background-jobs-and-live-events)         | [Notifications](../backend/FanFan.Api/Features/Notifications/), [push and service worker](offline/worker.md)                      |
| Change vendor sync or webhooks         | [Integrations](backend/integrations.md)                                        | [FestEngine operator guide in Russian](festengine-operator.md)                                                                    |
| Change authentication or session state | [Backend presentation](../backend/README.md#follow-a-request-through-the-code) | [State isolation and route guards](frontend/state.md)                                                                             |
| Build a component                      | [Component inventory](frontend/components.md)                                  | [Styling](frontend/styling.md), [forms](frontend/forms.md), [dialogs](frontend/modals.md), [accessibility](frontend/quality.md)   |
| Change Russian copy                    | [Editorial policy](../.agents/redpolitika.md)                                  | [Messages and localization](frontend/forms.md#6-language--copy)                                                                   |
| Add offline support                    | [Offline rules](offline.md)                                                    | [Persisted reads](offline/persistence.md), [queued writes](offline/writes.md), [screen behavior](offline/screens.md)              |

## Delivery and maintenance

- [Choose tests](testing.md) for the [backend](testing/backend.md), [frontend](testing/frontend.md) or [browser](testing/e2e.md).
- [Update dependencies and release versions](dependencies.md) or [publish images](deployment/images.md).
- [Deploy a release](deployment.md#deploying), [check health](deployment/monitoring.md) or [roll back](deployment/operations.md#pinning-a-build-and-rolling-back).
- [Verify backups or recover a database](deployment/backups.md).
- [Configure an installation for another event](deployment.md#reusing-this-for-another-event) or [configure a reverse proxy](deployment/proxy.md).
- [Look up an architecture decision](adr/README.md) or [maintain agent tooling](../.agents/context/agent-tooling.md).

Browse all [backend](backend.md), [frontend](frontend.md), [offline](offline.md)
and [deployment](deployment.md) topics.
