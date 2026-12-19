# ADR-0062: Use maintained libraries for .NET API infrastructure

- **Status:** Proposed
- **Date:** 2026-12-19
- **Deciders:** FanFan maintainers

## Context

The .NET port reimplemented HTML parsing, retry timing and key storage.
The frontend depends on the Python OpenAPI contract. Operators also need
error reports that omit the TicketsCloud webhook token.

## Decision

Use [HtmlSanitizer](https://github.com/mganss/HtmlSanitizer) with the notification
allowlist and the [EF Core key store](https://learn.microsoft.com/aspnet/core/security/data-protection/implementation/key-storage-providers#entity-framework-core)
with its default key schema. Use [HTTP resilience handlers](https://learn.microsoft.com/dotnet/core/resilience/http-resilience)
for provider calls. Enable [Sentry.AspNetCore](https://docs.sentry.io/platforms/dotnet/guides/aspnetcore/)
when a DSN is configured and scrub webhook paths before export.

## Consequences

The HTML parser can change entity escaping and repair malformed markup.
Telegram and VK use separate token buckets that permit short bursts.
Wolverine still owns delivery retries. The health endpoint and event
stream use ASP.NET Core primitives and keep their existing public formats.
