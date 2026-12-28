# Choosing where to put a FanFan setting

Give each default one owner. Use a typed option for a fallback that should
work even without JSON. Put shared deployment policy in tracked JSON and
supply installation-specific values at deployment. ASP.NET Core supports
both code and JSON defaults.

| Where                                                       | FanFan example                  | Reason                                                                                             |
| ----------------------------------------------------------- | ------------------------------- | -------------------------------------------------------------------------------------------------- |
| [Options class](FanFan.Api/Configuration/FanFanOptions.cs)  | `DatabaseOptions.Port = 5432`   | PostgreSQL has a conventional port. An installation can override it.                               |
| [Base JSON](FanFan.Api/appsettings.json)                    | `Logging:Console:FormatterName` | Operators can see the shared logging policy alongside its formatter settings.                      |
| [Development JSON](FanFan.Api/appsettings.Development.json) | `Web:PublicUrl`                 | The local frontend address applies only to development.                                            |
| Deployment environment                                      | `Web__PublicUrl`                | Each installation supplies its own public origin.                                                  |
| Development User Secrets or deployment secret manager       | `Database:Password`             | Keep credentials outside tracked files. See [production setup](#staging-and-production-checklist). |

Microsoft's .NET 11 Web API template puts logging and allowed hosts in
[base JSON](https://github.com/dotnet/aspnetcore/blob/v11.0.1/src/ProjectTemplates/Web.ProjectTemplates/content/WebApi-CSharp/appsettings.json)
and selects logging levels in [Development JSON](https://github.com/dotnet/aspnetcore/blob/v11.0.1/src/ProjectTemplates/Web.ProjectTemplates/content/WebApi-CSharp/appsettings.Development.json).
The [options guide](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/configuration/options?view=aspnetcore-11.0)
shows how to bind related values and validate them at startup.

Organizers manage festival dates, voting, quest rules, stage timing and ticket
role mappings in PostgreSQL. [Set the dates for each edition](../docs/deployment/operations.md#set-dates-for-a-festival-edition)
through the organizer API. These values have no deployment overrides.

## Which value wins?

[Program.cs](FanFan.Api/Program.cs) calls `WebApplication.CreateBuilder(args)`.
For ordinary application keys, the last provider with a value wins.
The [ASP.NET Core configuration guide](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/configuration/?view=aspnetcore-11.0)
and [.NET 11.0.1 host source](https://github.com/dotnet/runtime/blob/v11.0.1/src/libraries/Microsoft.Extensions.Hosting/src/HostingHostBuilderExtensions.cs#L237-L268)
give this order from lowest to highest priority.

1. `appsettings.json`, then `appsettings.{Environment}.json`.
2. `{ApplicationName}.settings.json`, then its environment-specific variant.
   FanFan ships neither file.
3. User Secrets in Development.
4. Environment variables. A double underscore maps to a colon.
5. Command-line arguments.

[AddFanFanOptions](FanFan.Api/Bootstrap/FanFanOptionsRegistration.cs) binds
the resulting keys to options and registers startup validation. A property
initializer runs when the object is created. The [.NET binder](https://github.com/dotnet/runtime/blob/v11.0.1/src/libraries/Microsoft.Extensions.Configuration.Binder/src/ConfigurationBinder.cs#L292-L320)
leaves a simple scalar fallback in place when its key is absent.
For example, `Database__Port=5433` overrides the fallback of 5432. If a
deployment must supply a value, validate its presence. A plausible fallback
can hide an incomplete deployment.

The API never opens a dotenv file. Compose supplies the values to the process.

## Local Compose overrides

[Compose](../compose.yaml) uses the root `.env` for interpolation and the API environment.
The API, database initializer and backup service all take the database name, user and
password from the same [interpolated values](https://docs.docker.com/compose/how-tos/environment-variables/variable-interpolation/).
Exported shell values take precedence. Clear stale overrides before deploying.
The API connects to `db:5432` and mounts the VAPID key read-only.
`DB_PORT` changes the host port only. For parallel checkouts, choose distinct
`DB_PORT`, `APP_PORT` and `FRONTEND_PORT` values and set `Web__PublicUrl` to the Vite origin. The [development overlay](../deploy/compose.dev.yaml)
selects Development and runs the API under your user ID.

## Browser configuration

The [production shell](FanFan.Api/Bootstrap/SpaHosting.cs) includes only the
public origin and selected `Client` fields. Everyone can read them. Use
`Web__PublicUrl` for the HTTPS origin, with no path, query or credentials.
Set `Client__Sentry__Dsn` to a public HTTPS DSN. Its environment defaults to
`production` and `Client__Sentry__TracesSampleRate` accepts 0 through 1.
Set `Client__Umami__ScriptUrl` and `Client__Umami__WebsiteId` together.
Only use a trusted HTTPS script because it runs with the visitor's access.
Leave each integration unset to disable it. See [deployment](../docs/deployment.md)
for changing settings and [monitoring](../docs/deployment/monitoring.md) for checks.

## Local credentials

When `.env` is absent, `just dev` calls `just bootstrap`. Run `just bootstrap` directly to prepare a host setup or recheck file permissions.
It runs the standalone CLI in Development. The equivalent command is
`DOTNET_ENVIRONMENT=Development dotnet run --project backend/FanFan.Api -- bootstrap "$PWD"`.
Use the simple, unquoted `KEY=value` format in [.env.example](../.env.example).
Bootstrap validates the file independently of shell overrides. Run `just doctor` to check the resolved API settings and key mount.

On first use the CLI generates three independent 64-character hexadecimal
values with [RandomNumberGenerator](https://learn.microsoft.com/en-us/dotnet/api/system.security.cryptography.randomnumbergenerator.gethexstring)
and creates or validates `secrets/private_key.pem`. It publishes each file
with owner-only permissions. Repeating setup preserves existing files.
Bootstrap rejects existing files with group or other permissions. Run
`chmod 0600 .env secrets/private_key.pem` on the existing files and retry.

- For an existing database, restore its original `Database__Password` before
  starting the stack. Generating a new file does not change PostgreSQL's password.
- If you previously copied the template, fill both blank authentication keys
  with independent values. Preserve existing credentials.
- If a key disappears, restore it. To intentionally create a first key for
  an existing local configuration, run
  `dotnet run --project backend/FanFan.Api -- generate-vapid "$PWD/secrets"`.
  Replacing a lost key requires clients to subscribe again.
- Run `just doctor` after recovery. Keep production credentials outside this flow.

## Staging and production checklist

For the [production Compose stack](../docs/deployment.md), the API applies
migrations on startup. Keep one API instance during startup.

For a **standalone process**, Staging and Production default to separate
migrations. Apply them before starting the API. Replace the example
addresses below with your PostgreSQL host, public origin and SMTP relay.

```dotenv
DOTNET_ENVIRONMENT=Production
Web__PublicUrl=https://fan.example.org/
Database__Host=postgres.internal
Database__Name=fanfan
Mail__Host=smtp.example.org
Mail__Port=587
Mail__Sender=login@example.org
```

Supply the remaining required values through the deployment secret manager.
Use `Database__Password`, `Mail__Username`, `Mail__Password`, `Web__SecretKey`
and `Altcha__HmacKey`. Generate each authentication key
separately with `openssl rand -hex 32`. Rotation invalidates outstanding email
codes and ALTCHA challenges.
Override `Database__User` if the account differs from `fanfan`.
The [EF design factory](FanFan.Api/Data/FanFanDbContextDesignFactory.cs)
uses a placeholder connection for tooling. Environment overrides for the API
do not select a live database for that factory.

- Behind one proxy, set `Web__TrustedProxies__0` to its actual IP or network.
  Set `AllowedHosts` to accepted host names if the edge does not enforce them.
  [Web registration](FanFan.Api/Bootstrap/WebRegistration.cs) trusts one forwarded hop.
  CORS defaults to the public origin. An explicit list replaces that fallback.
- See [login configuration](#configure-login) for OAuth. Keep bot tokens, VK group tokens, sync API
  credentials and webhook secrets in the secret manager. The shared retention
  schedules live in `appsettings.json`. Set event-specific
  sync schedules and event IDs per deployment. See the [validator](FanFan.Api/Configuration/FanFanOptionsValidator.cs).
- Mount the VAPID private key read-only and set `Push__PrivateKeyPath` to its
  absolute path. Set `Push__Subscriber` to a contact email. The standalone
  [doctor](FanFan.Api/Cli/DoctorCommands.cs) always requires a key and checks
  the subscriber placeholder with `--production`. Normal startup permits
  missing push configuration. Run `dotnet FanFan.Api.dll doctor --production`
  from the published directory with the deployment environment. This checks
  settings and the key file without testing database or SMTP connectivity.
- Set `Sentry__Dsn` to enable error reporting with webhook token redaction.

## Configure login

Development logs codes when SMTP is absent. Only use synthetic addresses in
that mode. Development allows an empty
`Altcha__HmacKey` to disable challenges. Both code flows wait for SMTP
delivery via MailKit (STARTTLS on port 587 or implicit TLS on port 465) and
return 502 on delivery failure without a background queue. See
[ADR-0061](../docs/adr/0061-dotnet-mailkit.md).

For a host process, set `Web__EnabledOAuthProviders__0=telegram` and
`Web__EnabledOAuthProviders__1=vk` as needed. Supply the corresponding
`Bot__ClientId`, `Bot__ClientSecret`, `Vk__ClientId` and `Vk__ClientSecret`
through secure configuration. Register each callback at
`/api/auth/oauth/{provider}/callback` under the public site URL.
See [ADR-0059](../docs/adr/0059-dotnet-authentication.md).

## Validation rules

The API and doctor use the same [application](FanFan.Api/Configuration/FanFanOptionsValidator.cs)
and [database](FanFan.Api/Configuration/DatabaseOptionsValidator.cs) validators.

- Outside Development, use an HTTPS public URL and secure cookies even when
  the reverse proxy uses HTTP upstream. Generate two independent 64-character
  hexadecimal keys. Validation checks the format, rejects single-character
  repeats and compares keys without regard to case. It cannot verify randomness.
- Set `Web:SessionTouchThresholdSeconds` above zero and below
  `Web:SessionTtlSeconds`. The API renews a session when its remaining
  lifetime falls to the threshold. The defaults are six hours and 30 days.
- Set `Database:PoolSize` above zero and `Database:MaxOverflow` to zero or
  more. Their sum sets the [Npgsql maximum pool size](https://www.npgsql.org/doc/connection-string-parameters.html#pooling).
- [Key generation](FanFan.Api/Cli/VapidCommands.cs) writes to
  `secrets/private_key.pem` by default. Git and Docker exclude directories
  named `secrets` under this project. Keep deployment keys outside the checkout.
