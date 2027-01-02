# Fanapp guides by task

Start with the [local quickstart](../README.md#getting-started). Use the
[glossary](../GLOSSARY.md) for product terms and the [verification matrix](testing.md#verification-matrix)
to choose checks for each change. Agents should read [project instructions](../AGENTS.md) first.

## Application changes

See [the Vue client decision](adr/0072-vue-client.md) for framework choices.

| Task                                   | Start here                                    | Related guidance                                                                                                                |
| -------------------------------------- | --------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------- |
| Add a backend use case                 | [Add a feature](backend.md#add-a-feature)     | [Accounts](backend/accounts.md), [configuration](../backend/CONFIGURATION.md)                                                   |
| Change a database model                | [Persistence](backend/persistence.md)         | [Integration tests](testing/backend.md)                                                                                         |
| Change an endpoint                     | [API contract and generation](api.md)         | [Request walkthrough](../backend/README.md#follow-a-request-through-the-code), [client queries](frontend/state.md)              |
| Dispatch jobs or live updates          | [Jobs and live events](backend/jobs.md)       | [Notifications](../backend/FanFan.Api/Features/Notifications/), [push and service worker](offline/worker.md)                    |
| Edit the programme                     | [Schedule](backend/schedule.md)               | [Cache invalidation](backend.md#invalidate-public-caches-after-a-write)                                                         |
| Change vendor sync or webhooks         | [Integrations](backend/integrations.md)       | [FestEngine operator guide in Russian](festengine-operator.md)                                                                  |
| Change authentication or session state | [Accounts](backend/accounts.md)               | [State isolation and route guards](frontend/state.md)                                                                           |
| Build a component                      | [Component inventory](frontend/components.md) | [Styling](frontend/styling.md), [forms](frontend/forms.md), [dialogs](frontend/modals.md), [accessibility](frontend/quality.md) |
| Change Russian copy                    | [Editorial policy](../.agents/redpolitika.md) | [Messages and localization](frontend/forms.md#6-language--copy)                                                                 |
| Add offline support                    | [Offline rules](offline.md)                   | [Persisted reads](offline/persistence.md), [queued writes](offline/writes.md), [screen behavior](offline/screens.md)            |

## Delivery and maintenance

- [Choose tests](testing.md) for the [backend](testing/backend.md), [frontend](testing/frontend.md) or [browser](testing/e2e.md).
- [Update dependencies and release versions](dependencies.md) or [publish the application image](deployment/images.md).
- [Deploy a release](deployment.md#deploying), [check health](deployment/monitoring.md) or [roll back](deployment/operations.md#pinning-a-build-and-rolling-back).
- [Create an organizer](deployment/operations.md#create-an-organizer-and-manage-permissions) or [set festival dates](deployment/operations.md#set-dates-for-a-festival-edition).
- [Verify backups or recover a database](deployment/backups.md).
- [Configure an installation for another event](deployment.md#reusing-this-for-another-event) or [configure a reverse proxy](deployment/proxy.md).
- [Look up an architecture decision](adr/README.md) or [maintain agent tooling](../.agents/context/agent-tooling.md).

Browse all [backend](backend.md), [frontend](frontend.md), [offline](offline.md)
and [deployment](deployment.md) topics.
