# Choosing where to put a FanFan setting

Give each default one owner. Use a typed option for a fallback that should
work even without JSON. Put shared deployment policy in tracked JSON and
supply installation-specific values at deployment. ASP.NET Core supports
both code and JSON defaults.

| Where                                                       | FanFan example                  | Reason                                                                                                      |
| ----------------------------------------------------------- | ------------------------------- | ----------------------------------------------------------------------------------------------------------- |
| [Options class](FanFan.Api/Configuration/FanFanOptions.cs)  | `DatabaseOptions.Port = 5432`   | PostgreSQL has a conventional port. An installation can override it.                                        |
| [Base JSON](FanFan.Api/appsettings.json)                    | `Logging:Console:FormatterName` | Operators can see the shared logging policy alongside its formatter settings.                               |
| [Development JSON](FanFan.Api/appsettings.Development.json) | `Web:PublicUrl`                 | The local frontend address applies only to development.                                                     |
| Deployment environment                                      | `Web__PublicUrl`                | Each installation supplies its own public origin.                                                           |
| Development User Secrets or deployment secret manager       | `Database:Password`             | Keep credentials outside tracked files. See [production setup](README.md#configure-staging-and-production). |

Microsoft's .NET 11 Web API template puts logging and allowed hosts in
[base JSON](https://github.com/dotnet/aspnetcore/blob/v11.0.1/src/ProjectTemplates/Web.ProjectTemplates/content/WebApi-CSharp/appsettings.json)
and selects logging levels in [Development JSON](https://github.com/dotnet/aspnetcore/blob/v11.0.1/src/ProjectTemplates/Web.ProjectTemplates/content/WebApi-CSharp/appsettings.Development.json).
The [options guide](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/configuration/options?view=aspnetcore-11.0)
shows how to bind related values and validate them at startup.

Organizers manage festival dates, voting, quest rules, stage timing and ticket
role mappings in PostgreSQL. [Set the dates for each edition](README.md#set-dates-for-a-festival-edition)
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

## Local Compose overrides

[Compose](compose.yaml) uses [.env.example](.env.example) as a template for
an optional, untracked `.env`. [Compose interpolation](https://docs.docker.com/compose/how-tos/environment-variables/variable-interpolation/)
only passes values referenced in the service definition. The API never reads
the file. The stack fixes `DOTNET_ENVIRONMENT=Development` and `Database__Host=db`.

- `Database__Password` sets the local password on both services.
- `Web__PublicUrl` selects the local frontend origin.
- `Web__SecretKey` and `Altcha__HmacKey` override local authentication defaults.
- `Sentry__Dsn` enables reporting. Keep it unset for ordinary local work.

Adding `Mail__Host` or `Web__EnabledOAuthProviders__0` here alone has no effect.
For integration testing, explicitly map the needed keys in a local Compose
override or run the API on the host with [User Secrets](https://learn.microsoft.com/en-us/aspnet/core/security/app-secrets?view=aspnetcore-11.0).
User Secrets are unencrypted and only loaded by default in Development.

## Local credentials

From `backend-dotnet/`, run `just bootstrap` before the first database start.
It runs the standalone CLI in Development. The equivalent command is
`DOTNET_ENVIRONMENT=Development dotnet run --project FanFan.Api -- bootstrap "$PWD"`.
Use the simple, unquoted `KEY=value` format in [.env.example](.env.example).
Bootstrap validates the file independently of shell overrides. Compose resolves
those overrides when you run `just doctor`.

On first use the CLI generates three independent 64-character hexadecimal
values with [RandomNumberGenerator](https://learn.microsoft.com/en-us/dotnet/api/system.security.cryptography.randomnumbergenerator.gethexstring)
and creates or validates `secrets/private_key.pem`. It publishes each file
with owner-only permissions. Repeating setup preserves existing files.
Bootstrap rejects existing files with group or other permissions. Run
`chmod 0600 .env secrets/private_key.pem` on the existing files and retry.
The [Compose override](compose.bootstrap.yaml) runs the API as your numeric
user ID and mounts the private key read-only. The [local recipes](justfile)
supply `LOCAL_UID` and select both Compose files.

- For an existing database, restore its original `Database__Password` before
  starting the stack. Generating a new file does not change PostgreSQL's password.
- If you previously copied the template, fill both blank authentication keys
  with independent values. Preserve existing credentials.
- If a key disappears, restore it. To intentionally create a first key for
  an existing local configuration, run
  `dotnet run --project FanFan.Api -- generate-vapid "$PWD/secrets"`.
  Replacing a lost key requires clients to subscribe again.
- Run `just doctor` after recovery. Keep production credentials outside this flow.

## Staging and production checklist

These are example **process environment** values for a deployment with a
separate PostgreSQL host and SMTP relay. Replace the example addresses.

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
and `Altcha__HmacKey`. Generate the two authentication keys independently
as described in the [authentication guide](README.md#authentication-and-accounts).
Override `Database__User` if the account differs from `fanfan`. Run migrations
separately. The [EF design factory](FanFan.Api/Data/FanFanDbContextDesignFactory.cs)
uses a placeholder connection for tooling. Environment overrides for the API
do not select a live database for that factory.

- Behind one proxy, set `Web__TrustedProxies__0` to its actual IP or network.
  Set `AllowedHosts` to accepted host names if the edge does not enforce them.
  [Web registration](FanFan.Api/Bootstrap/WebRegistration.cs) trusts one forwarded hop.
  CORS defaults to the public origin. An explicit list replaces that fallback.
- For OAuth, set indexed provider names and matching client IDs. Inject
  client secrets separately. Keep bot tokens, VK group tokens, sync API
  credentials and webhook secrets in the secret manager. The shared retention
  schedules live in `appsettings.json`. Set event-specific
  sync schedules and event IDs per deployment. See the [validator](FanFan.Api/Configuration/FanFanOptions.cs).
- Mount the VAPID private key read-only and set `Push__PrivateKeyPath` to its
  absolute path. Set `Push__Subscriber` to a contact email. The standalone
  [doctor](FanFan.Api/Cli/DoctorCommands.cs) always requires a key and checks
  the subscriber placeholder with `--production`. Normal startup permits
  missing push configuration. Run `dotnet FanFan.Api.dll doctor --production`
  from the published directory with the deployment environment. This checks
  settings and the key file without testing database or SMTP connectivity.

## Validation rules

The API and doctor use the same [application](FanFan.Api/Configuration/FanFanOptions.cs)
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
