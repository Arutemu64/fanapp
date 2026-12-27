# ADR-0061: Use MailKit for SMTP login and confirmation codes

- **Status:** Accepted
- **Date:** 2026-12-18
- **Deciders:** FanFan maintainers

## Context

The .NET API sends one-time login and email-confirmation codes synchronously
over SMTP so delivery failures return `502 EMAIL_DELIVERY_FAILED` and release
the resend cooldown ([ADR-0059](0059-dotnet-authentication.md)).

The initial implementation used `System.Net.Mail.SmtpClient`. Microsoft
discourages `SmtpClient` for new development in favor of
[MailKit](https://learn.microsoft.com/en-us/dotnet/api/system.net.mail.smtpclient).
`SmtpClient` only supports explicit STARTTLS (port 587) and cannot connect to
implicit TLS relays (port 465). It also lacks clean control over `Message-ID`
domain generation, MIME structure with `AlternateViews`, and structured SMTP
status codes on failures.

## Decision

Use [MailKit](https://www.nuget.org/packages/MailKit/) for both code flows.
Require implicit TLS on port 465 and STARTTLS elsewhere. Send plain text
and HTML with the code in the subject and preheader for mobile readers.

## Consequences

Log only the relay host, port, error type and SMTP status. A raw exception
can expose the address or code. A disconnect failure after SMTP acceptance
must not trigger a second send.

A vendor HTTP API would tie login to one provider. SMTP keeps the relay
configurable per deployment.
