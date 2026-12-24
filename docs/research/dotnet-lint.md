# C# lint rules for developers new to Fanapp

Keep the existing analyzers. Start by catching mistakes in request handlers.
Use editor suggestions to help readers understand arguments and conditions.
In Fanapp, every new warning can block a pull request.

## What already fails the build

Reviewed on 24 December 2026 at `91290fa0`. Both [backend projects](../../backend/Directory.Build.props)
target .NET 11 with nullable checks, `latest-recommended`,
[build-time style analysis](https://learn.microsoft.com/en-us/dotnet/fundamentals/code-analysis/overview#code-style-analysis)
and warnings as errors. [EditorConfig](../../backend/.editorconfig) requires
braces, file-scoped namespaces and imports outside the namespace. CSharpier
owns formatting. StyleCop checks one top-level type per file in the API's
Data directory. Feature DTOs can stay together.

Trace the profile update from [CurrentUserEndpoints](../../backend/FanFan.Api/Features/Users/CurrentUserEndpoints.cs)
to [CurrentUserService](../../backend/FanFan.Api/Features/Users/CurrentUserService.cs).
Three checks already run. A small Web SDK project with deliberate mistakes
and Fanapp's settings confirmed all three warnings.

- **Cancellation.** ASP.NET Core binds `ct` to [RequestAborted](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/minimal-apis/parameter-binding?view=aspnetcore-11.0).
  Follow it through validation and the service to `SaveChangesAsync`.
  [CA2016](https://learn.microsoft.com/en-us/dotnet/fundamentals/code-analysis/quality-rules/ca2016)
  catches missing forwarding of a trailing token. A background job can have a different lifetime.
- **Response.** When extracting a handler, check which overload receives it.
  A [RequestDelegate discards the result of `Task<T>`](https://learn.microsoft.com/en-us/aspnet/core/diagnostics/asp0016?view=aspnetcore-11.0)
  (ASP0016). Keep the route handler overload and test the expected 204 response.
- **Routing.** [ASP0022](https://github.com/dotnet/AspNetCore.Docs/blob/main/aspnetcore/diagnostics/asp0022.md)
  only compares routes in the same block with metadata it understands.
  Test the real URL. Registrations in separate methods or custom extensions
  like `WithContract` can hide conflicts.

Field naming has a separate [build setting](https://learn.microsoft.com/en-us/dotnet/fundamentals/code-analysis/style-rules/naming-rules).
A deliberately misnamed field only produced a build warning after setting
`dotnet_diagnostic.IDE1006.severity = warning`. That affects every naming rule.
Check private static fields before enabling it. The current private field
selector matches them even though its name says “instance”.

## Rules adopted for the API

1. **Catch unused route parameters** with [ASP0018](https://learn.microsoft.com/en-us/aspnet/core/diagnostics/asp0018?view=aspnetcore-11.0).
   If a route contains `{id}` and the handler ignores it, check how the value
   is bound before changing a public URL. The analyzer can miss properties
   decorated with `[FromRoute]` inside a model.
2. **Catch blocking calls in async feature code** with [CA1849](https://learn.microsoft.com/en-us/dotnet/fundamentals/code-analysis/quality-rules/ca1849).
   Prefer `await` over `.Result` or `.Wait()` so [requests can share the thread pool](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/best-practices?view=aspnetcore-11.0#avoid-blocking-calls).
   All 17 API findings were CLI output calls. Scope this check to features.
   Avoid promoting the overlapping [MA0042](https://github.com/meziantou/Meziantou.Analyzer/blob/main/docs/Rules/MA0042.md) at the same time.
3. **Make visibility explicit** with [IDE0040](https://learn.microsoft.com/en-us/dotnet/fundamentals/code-analysis/style-rules/ide0040).
   Seeing `internal` on a service and `private` on a helper saves a newcomer
   from memorizing different defaults. Exempt public interface members.
4. **Name ambiguous flags** with [MA0003](https://github.com/meziantou/Meziantou.Analyzer/blob/main/docs/Rules/MA0003.md).
   Suggest names for boolean literals on methods and constructors with at
   least two parameters. In [FestEngineSignature](../../backend/FanFan.Api/Features/Schedule/FestEngineSignature.cs),
   a reader has to look up both flags in `new(false, true)`. The same
   declaration with names explains what happens to malformed input.

```csharp
private static readonly UTF8Encoding StrictUtf8 = new(
    encoderShouldEmitUTF8Identifier: false,
    throwOnInvalidBytes: true
);
```

Keep this suggestion optional. In [CurrentUserService](../../backend/FanFan.Api/Features/Users/CurrentUserService.cs),
`SetProperty(u => u.ReceiveVkNotifications, true)` already names the setting.

## Results on this checkout

I built disposable copies of both projects in Release mode with
[SDK 11.0.101](../../backend/global.json). The baseline passed with zero warnings.
For the survey I temporarily raised individual rules to warnings, turned off
`TreatWarningsAsErrors` and counted each diagnostic once per source location.
These counts show how many places a developer would need to review.
They do not measure defects or learning outcomes.

| Rule tested                                                                                                                                                                  |   API | Tests | Recommendation                                                                                                                                  |
| ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ----: | ----: | ----------------------------------------------------------------------------------------------------------------------------------------------- |
| [IDE0008](https://learn.microsoft.com/en-us/dotnet/fundamentals/code-analysis/style-rules/ide0007-ide0008) explicit types except when apparent, including explicit built-ins | 1,089 | 1,147 | Use judgment when a method name already conveys the type.                                                                                       |
| [IDE0058](https://learn.microsoft.com/en-us/dotnet/fundamentals/code-analysis/style-rules/ide0058) unused expression result                                                  |   579 |   198 | Skip enforcement. Fluent route registration intentionally ignores the final builder.                                                            |
| [MA0051](https://github.com/meziantou/Meziantou.Analyzer/blob/main/docs/Rules/MA0051.md) default method limits                                                               |    45 |    43 | Keep disabled. Route registrations and EF mappings often run long.                                                                              |
| MA0003 default boolean and null checks                                                                                                                                       |    41 |    64 | The narrower boolean rule above flagged eight API arguments.                                                                                    |
| [IDE0060](https://learn.microsoft.com/en-us/dotnet/fundamentals/code-analysis/style-rules/ide0060) unused parameters                                                         |    21 |     0 | Check framework signatures before removing a parameter.                                                                                         |
| CA1849 across both projects                                                                                                                                                  |    17 |     2 | No findings under API Features.                                                                                                                 |
| IDE0040 with `always`                                                                                                                                                        |    15 |     0 | Exempting public interface members cleared all 15.                                                                                              |
| [IDE0048](https://learn.microsoft.com/en-us/dotnet/fundamentals/code-analysis/style-rules/ide0047-ide0048) parentheses for clarity                                           |     4 |     0 | Suggest grouping mixed operators to make precedence clear.                                                                                      |
| [IDE0059](https://learn.microsoft.com/en-us/dotnet/fundamentals/code-analysis/style-rules/ide0059) unused assignment                                                         |     1 |     0 | In [ClassifyRange](../../backend/FanFan.Api/Common/Validation/InputModelBinder.cs), keep the type check and drop the unused binding `maxConv`.  |
| [CA1502](https://learn.microsoft.com/en-us/dotnet/fundamentals/code-analysis/quality-rules/ca1502) cyclomatic complexity above 25                                            |     1 |     0 | Review [FinishCallbackAsync](../../backend/FanFan.Api/Features/Auth/SocialAuthService.cs) at 26. Look for an independent decision worth naming. |

For example, in `isOwner || (canEdit && isOpen)` the parentheses make it clear
that only the second branch requires an open event.

## Active configuration

[Backend EditorConfig](../../backend/.editorconfig) applies ASP0018 and IDE0040
as warnings across the API and CA1849 only under Features. MA0003, IDE0048,
IDE0059 and CA1502 are editor suggestions. Run `just backend-check` for the
build and formatting checks. The table above records findings before cleanup.

For [code review](../../backend/AGENTS.md), ask a trainee to explain the
success path and one failure path. If they need to trace a nested conditional,
try a guard clause. If they need to open a helper to learn what it does,
improve its name. A line limit cannot answer either question.
