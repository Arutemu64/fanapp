# FAN FAN backend

The ASP.NET Core API serves the web app, runs background jobs and provides
operator commands. PostgreSQL stores application data and queued work.

## Run locally with Docker

Follow the [quickstart](../README.md#getting-started) from the repository root.
Compose publishes the API on port 8000. Check [readiness](http://127.0.0.1:8000/debug/ready)
and the [development OpenAPI document](http://127.0.0.1:8000/openapi/v1.json).
Run `docker compose logs app db` to investigate startup problems.

## Follow a request through the code

1. Start at [Program.cs](FanFan.Api/Program.cs). It dispatches CLI commands,
   registers services and maps routes. [Bootstrap](FanFan.Api/Bootstrap/)
   contains the middleware and OpenAPI setup.
2. Open the matching feature under [Features](FanFan.Api/Features/).
   Follow the route in `*Endpoints.cs` to its service. Look in `*Dtos.cs` for
   request and response types. [Settings](FanFan.Api/Features/Settings/)
   is a small example.
3. Check [Common](FanFan.Api/Common/) for authorization, validation and
   error responses. Follow database access through
   [FanFanDbContext](FanFan.Api/Data/FanFanDbContext.cs) to the
   [entities](FanFan.Api/Data/Entities/) and [mappings](FanFan.Api/Data/Configurations/).
4. For work that continues after the response, follow the message to its
   handler in the feature. [Jobs](FanFan.Api/Jobs/) configures Wolverine
   queues, schedules and retries.

For operator commands see [Cli](FanFan.Api/Cli/). Append `--help` to a
command such as `doctor` or `users create` to see its arguments.

## Run the API without Docker Compose

Install the [pinned SDK](global.json) and create a dedicated PostgreSQL database named
`fanfan` owned by `fanfan`. Compose already uses host port 5432 when running.
From `backend`, set the password with [User Secrets](https://learn.microsoft.com/en-us/aspnet/core/security/app-secrets?view=aspnetcore-11.0)
and run the API in Development. Replace the sample password with your local one.
User Secrets live outside the checkout and are unencrypted.

```sh
dotnet user-secrets set "Database:Password" "local-only" --project FanFan.Api
DOTNET_ENVIRONMENT=Development dotnet run --project FanFan.Api -- --urls http://127.0.0.1:8000
```

For [hot reload](https://learn.microsoft.com/en-us/dotnet/core/tools/dotnet-watch)
during C# edits, use `DOTNET_ENVIRONMENT=Development ASPNETCORE_URLS=http://127.0.0.1:8000 dotnet watch --project FanFan.Api`
in the same directory. The Docker workflow rebuilds the API image on backend changes.

Development uses `127.0.0.1:5432`, user `fanfan` and database `fanfan`.
It applies migrations on startup, serves OpenAPI and allows HTTP cookies.
Set `Database__MigrateOnStartup=false` to skip migrations. Override connection
fields with `Database__Host`, `Database__Port`, `Database__Name` and `Database__User`.

## Make a change

- [Backend guide](../docs/backend.md) and [coding conventions](AGENTS.md)
- [API contract and client generation](../docs/api.md#api-contract-and-generation)
- [Configuration](CONFIGURATION.md) and [deployment](../docs/deployment.md)
- [Build, tests and generated handlers](../docs/testing/backend.md)
- [Organizer setup and festival dates](../docs/deployment/operations.md)
