# Reducing handwritten code in the .NET backend

This note records the initial evaluation before implementation.
[ADR-0063](../adr/0063-dotnet-library-boundaries.md) records the subsequent
decision to use all five packages. File sizes below describe the original code.

Reviewed on 19 December 2026 against the [net11.0 target](../../backend-dotnet/Directory.Build.props)
and [central package list](../../backend-dotnet/Directory.Packages.props).
NuGet lifetime downloads indicate adoption and include repeat installs. Release
dates show recent maintenance. The shortlisted packages publish .NET Standard 2.0
or .NET 8 assets usable from .NET 11. This review did not install or run them.

## Schedule import with ExcelDataReader or ClosedXML

Prefer [ExcelDataReader](https://github.com/ExcelDataReader/ExcelDataReader#using-the-reader-methods)
for a read-only import. Its base package can read the first sheet row by row
with `Read()` and leave the upload stream open with `LeaveOpen = true`.
ClosedXML loads an editable workbook and adds dependencies including the Open XML SDK.
Use its [CachedValue](https://docs.closedxml.io/en/latest/concepts/formula-calculation.html#cell-values)
to preserve stored formula results. Reading `Value` can recalculate them.

Both projects shipped stable releases in 2026. On 19 December 2026, NuGet reported
132.3 million lifetime downloads for [ExcelDataReader](https://www.nuget.org/packages/ExcelDataReader/3.9.0)
(3.9.0, 16 June) and 273.3 million for [ClosedXML](https://www.nuget.org/packages/ClosedXML/0.105.1)
(0.105.1, 25 July).

Keep [XlsxReader](../../backend-dotnet/FanFan.Api/Features/Schedule/XlsxReader.cs)
until tests confirm the same XLSX-only scope, sparse row numbers, cancellation,
`UnreadableFile` errors and 8,388,608-character limit per expanded XML part.
Check numeric precision and date styles against [ScheduleSpreadsheet](../../backend-dotnet/FanFan.Api/Features/Schedule/ScheduleSpreadsheet.cs).
It requires integral `decimal` values in numeric fields. Converting a `double`
can hide a fractional part, and date-formatted numbers must still fail validation.

Use the [spreadsheet tests](../../backend-dotnet/FanFan.Tests/Features/Schedule/ScheduleSpreadsheetTests.cs)
as the baseline. Add fixtures for a fractional number that rounds to an integer
as a double and an oversized XML part. If enforcing the same rules still requires
parsing the underlying XML, keep the current reader.

## HTTP test doubles with RichardSzalay.MockHttp

[NuGet](https://www.nuget.org/packages/RichardSzalay.MockHttp/7.1.0) reports
58.5 million downloads and version 7.1.0 on 8 August 2026.
The [library](https://github.com/richardszalay/mockhttp) provides reusable
request matching, ordered expectations and verification of outstanding requests.

Five custom handlers appear across [TicketsCloud](../../backend-dotnet/FanFan.Tests/Features/Sync/TicketsCloudAndSyncTests.cs),
[Cosplay2](../../backend-dotnet/FanFan.Tests/Features/Sync/Cosplay2SyncTests.cs),
[social login](../../backend-dotnet/FanFan.Tests/Features/Auth/SocialProviderTests.cs)
and [notifications](../../backend-dotnet/FanFan.Tests/Features/Notifications/NotificationUnitTests.cs).
Start with the two synchronous sync stubs. Match query parameters and headers
directly. Keep custom handlers where the test controls timing or cancellation.
A shared delegate handler also removes the duplicated stub if matching adds little.

## Operator commands with System.CommandLine

[NuGet](https://www.nuget.org/packages/System.CommandLine/3.0.1) reports
126.6 million downloads and version 3.0.1 on 8 December 2026.
[Microsoft's parser](https://learn.microsoft.com/en-us/dotnet/standard/commandline/)
can generate help from the same command definitions it uses to parse arguments.
It could replace the option loops in [users create](../../backend-dotnet/FanFan.Api/Cli/UserCommands.cs)
and [doctor](../../backend-dotnet/FanFan.Api/Cli/DoctorCommands.cs) and the duplicated
usage strings in [OperatorCli](../../backend-dotnet/FanFan.Api/Cli/OperatorCli.cs).

Try both commands together. Check both spellings of `--role`, password prompts,
exit codes, output streams and standalone execution before database setup.
Keep email normalization and role policy in FanFan. Leave the simple positional
commands alone if command definitions cost more lines than they remove.

## PostgreSQL locks with DistributedLock.Postgres

[NuGet](https://www.nuget.org/packages/DistributedLock.Postgres/1.3.2) reports
23.9 million downloads and version 1.3.2 on 11 November 2026.
The [Postgres provider](https://github.com/madelson/DistributedLock/blob/master/docs/DistributedLock.Postgres.md)
could replace the connection, acquisition and disposal code in
[SyncRunTracker](../../backend-dotnet/FanFan.Api/Features/Sync/SyncRunTracker.cs).
It cannot decide when a sync run is stale or record its outcome.

Defer this for one caller. A string key can map to a different lock from
PostgreSQL's `hashtextextended(key, 0)`. During a rolling deployment both
versions could start the same sync. Preserve the existing numeric key and test
immediate failure under contention with the old SQL holding the lock.
Leave the single transaction-scoped lock in [ScheduleEditor](../../backend-dotnet/FanFan.Api/Features/Schedule/ScheduleEditor.cs) alone.

## A newer package worth tracking

The official [Altcha](https://www.nuget.org/packages/Altcha/1.2.0) package
shipped 1.2.0 on 17 November 2026. Its 42,400 downloads put it well below the
other candidates. Its [challenge and verification APIs](https://github.com/altcha-org/altcha-lib-dotnet)
could replace much of the protocol handling in the 287-line
[CaptchaService](../../backend-dotnet/FanFan.Api/Features/Auth/CaptchaService.cs).
Keep rate limits, atomic replay prevention, expiry policy and error mapping.
Verify existing client payloads and in-flight challenges across versions before
considering a switch. The core package leaves replay prevention to the caller.

## Where a library would save little

- [InputModelBinder](../../backend-dotnet/FanFan.Api/Common/Validation/InputModelBinder.cs)
  spends much of its 502 lines preserving missing versus null values, translating
  JSON paths and returning specific validation codes. A rules library would
  leave those compatibility requirements in place.
- [TicketsCloud](../../backend-dotnet/FanFan.Api/Integrations/TicketsCloud/TicketsCloudClient.cs)
  and [Cosplay2](../../backend-dotnet/FanFan.Api/Integrations/Cosplay2/Cosplay2Client.cs)
  each have one generic GET helper. A generated HTTP client would still need
  pagination, filtering, provider-specific errors and mapping.
