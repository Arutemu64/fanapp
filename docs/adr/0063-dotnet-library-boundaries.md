# ADR-0063: Delegate .NET protocol handling to libraries

- **Status:** Accepted
- **Date:** 2026-12-19
- **Deciders:** FanFan maintainers

## Context

Handwritten parsers, protocol code and test doubles duplicate maintained libraries.
A release must keep existing CAPTCHA challenges valid and prevent two workers from
running the same sync. Schedule imports must retain the error locations and
upload limits that organizers rely on.

## Decision

Use libraries for parsing and protocol operations. Keep FanFan policy and
compatibility checks in the calling feature.

- [ExcelDataReader](https://github.com/ExcelDataReader/ExcelDataReader)
  handles shared strings, cached values and cell formats. Its
  [numeric parser](https://github.com/ExcelDataReader/ExcelDataReader/blob/f3343f5524518923bdeb4801e5003c0417fd35f3/src/ExcelDataReader/Core/OpenXmlFormat/XmlFormat/XmlWorksheetReader.cs)
  uses doubles. Keep a bounded XML pass for exact decimal values and upload limits.
- [System.CommandLine](https://learn.microsoft.com/dotnet/standard/commandline/)
  parses operator commands and generates help. Keep standalone commands
  independent of application startup. Disable response files so a password
  starting with `@` stays literal.
- [Altcha](https://github.com/altcha-org/altcha-lib-dotnet) creates and verifies
  v2 challenges. Keep the existing signing secrets, IP limits and single-use
  PostgreSQL claims from [ADR-0037](0037-self-hosted-altcha-over-yandex-smartcaptcha.md).
- [DistributedLock.Postgres](https://github.com/madelson/DistributedLock/blob/master/docs/DistributedLock.Postgres.md)
  owns the sync lock until completion or disposal. Ask PostgreSQL for the
  existing numeric key with `hashtextextended` and try once without waiting.
- Use [MockHttp](https://github.com/richardszalay/mockhttp) in tests for sync
  request matching. Keep the asynchronous handler for cancellation and timeouts.

## Consequences

The spreadsheet import reads the first sheet twice. Each lock attempt needs a
query for the key. The [ALTCHA verifier](https://github.com/altcha-org/altcha-lib-dotnet/blob/28fef90a01ed73ea5d234ba24a37560d022253c7/src/Altcha/AltchaPow.cs)
checks system UTC as well as FanFan's check against its injected clock.
Tests that issue valid challenges must keep both clocks within the challenge lifetime.

## Alternatives considered

ClosedXML provides a workbook model that a first-sheet import does not need.
A generated vendor client would still need paging, filtering and
provider-specific error handling around the few GET requests. Keep those clients small.
