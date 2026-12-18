# Working in backend-dotnet

Follow the [repository rules](../AGENTS.md). The FastAPI and SQLAlchemy guides
cover the Python backend. For C#, start with the [request walkthrough](README.md#follow-a-request-through-the-code).
For a port, find the behavior in the [inventory](INVENTORY.md) and check the
[plan](PLAN.md) for compatibility requirements.

## Make the code easy to follow

- Write for a teammate who knows HTTP and SQL but is new to C#. Choose the
  simplest implementation that meets the requirement. Keep the diff focused.
- Give methods one job. Use descriptive names and guard clauses for early exits.
  Prefer ordinary branches over nested ternaries or intricate pattern matching.
- Use `var` when the type is clear from the expression. Spell out the type
  when a reader would have to look up a method signature to understand it.
- Use LINQ when it makes filtering or projection easier to read. For several
  steps with side effects, use a loop. Keep database filters in the query
  so PostgreSQL applies them before rows are loaded.
- Comment on a constraint or surprising decision. Skip explanations of syntax.

## Extend a feature

- Keep routes, request and response types, and business logic together under
  `FanFan.Api/Features/<Feature>/`. Follow Settings for the split between
  HTTP handling and service logic. Register services and routes in `Program.cs`.
- Keep one top-level type per file in `FanFan.Api/Data/`, named after the type.
  `SA1402` enforces this rule during build via `StyleCop.Analyzers`.
- `Meziantou.Analyzer` runs across both projects with noisy non-app rules tuned
  in [`.editorconfig`](.editorconfig). Always specify `StringComparer` /
  `StringComparison` and `IFormatProvider` explicitly, and give regexes a timeout.
- Prefer composition and concrete services. Use built-in ASP.NET Core and EF
  functionality directly. Add an interface, factory, wrapper, base class or
  shared helper only when you can name a current problem it solves.
- Ask before adding dependencies. Measure a bottleneck before optimizing it.
- Await database and network calls. Pass the request's `CancellationToken`
  through to the operation so work can stop when the client disconnects.
  Use `AsNoTracking()` for entities you only read.
- Stick to C#, ASP.NET Core and EF Core defaults and naming conventions unless
  OpenAPI or wire compatibility requires otherwise. The .NET API starts on a
  fresh database with [manual user data transfer](PLAN.md#user-data-compatibility),
  so tables, columns and configuration follow standard .NET naming from the start.
- Check [API conventions](../docs/api.md) before changing a response.
  Preserve JSON field names, missing versus null values, error codes and permissions.
  Keep the full frontend client while the .NET contract covers only part of the API.

## Choose a skill

Use the relevant [dotnet/skills](https://github.com/dotnet/skills) guide in
[the shared skills directory](../.agents/skills/). Use `dotnet-webapi` for routes,
`optimizing-ef-core-queries` for queries, `csharp-refactoring` for behavior-preserving
edits and `test-authoring` for tests. Use `csharp-expert` to find other C# guidance.

## Before finishing

1. Add a regression test for changed behavior. Cover denied access as well as
   success for protected routes.
2. Run the [build, analyzer, test, migration and formatting checks](README.md#build-and-test)
   from `backend-dotnet/` (`dotnet csharpier check .` and `dotnet build`).
   Run `dotnet csharpier format .` to format code. Fix warnings at their source.
   Never suppress a warning just to pass the build without explaining why.
3. After the last Markdown or YAML edit, including batch progress updates,
   run `just root-lint` from the repository root before committing or pushing.
   Follow the [formatting instructions](README.md#build-and-test) for failures.
4. Review the diff for unnecessary abstractions and unrelated edits. Explain
   where execution starts, how the feature works and any unfamiliar C# construct
   you introduced. Report failed or skipped checks and why.

For language and framework details, see Microsoft's [C# conventions](https://learn.microsoft.com/en-us/dotnet/csharp/fundamentals/coding-style/coding-conventions),
[ASP.NET Core best practices](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/best-practices)
and [EF Core tracking guidance](https://learn.microsoft.com/en-us/ef/core/querying/tracking).
