# ASP.NET Core backend

Start with the [request walkthrough](../backend/README.md#follow-a-request-through-the-code)
and [coding conventions](../backend/AGENTS.md). [Program.cs](../backend/FanFan.Api/Program.cs)
dispatches operator commands and registers the API, hosted jobs and live events.

## Common task recipes

- Add a route and its service under [Features](../backend/FanFan.Api/Features/).
  Register both and update the [API contract](api.md).
- Change [persistence](backend/persistence.md) or [configuration](../backend/CONFIGURATION.md).
- Check [authentication](../backend/README.md#authentication-and-accounts),
  [background jobs](../backend/README.md#background-jobs-and-live-events) and
  [integrations](backend/integrations.md).
- Run [backend tests](testing/backend.md) and review [deployment](deployment.md).
