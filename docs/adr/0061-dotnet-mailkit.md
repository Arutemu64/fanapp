# ADR-0061: Use MailKit for SMTP login and confirmation codes

- **Status:** Proposed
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

Use [MailKit](https://www.nuget.org/packages/MailKit/) 5.1.1 (which depends
only on `MimeKit.Core`, without BouncyCastle) in `CodeDelivery` for SMTP
delivery.

- Enforce strict TLS with no plaintext fallback: `SecureSocketOptions.SslOnConnect`
  on port `465`, and `SecureSocketOptions.StartTls` on all other ports. Never
  use `Auto` or `StartTlsWhenAvailable`.
- Build `multipart/alternative` messages with `BodyBuilder` (plain text before
  HTML), preserve an explicit display name in `Mail:Sender` or default to
  `"ФАН ФАН"`, set `Message-ID` from the sender domain, and add
  `Auto-Submitted: auto-generated`.
- Keep the OTP code in the `Subject` line and hidden HTML preheader for mobile
  lock-screen usability, matching the Python backend.
- Validate `Mail:Sender` and `Mail:Timeout` (`1..300` seconds) at startup.
- Log only `Host`, `Port`, error type, and SMTP `StatusCode` on failure. Never
  attach the raw SMTP exception or log the code, recipient address, or password,
  because relay responses can echo recipient addresses.
- Disconnect best-effort after `SendAsync` succeeds so a dropped `QUIT` does
  not turn an accepted email into `502`.

## Consequences

Both port-587 STARTTLS and port-465 implicit TLS relays work with strict TLS
enforcement, and MailKit 5.x includes the STARTTLS buffer-flush fix for
[CVE-2026-41319](https://nvd.nist.gov/vuln/detail/CVE-2026-41319). Messages
carry aligned `Message-ID` headers and `Auto-Submitted` metadata without
pulling BouncyCastle into the API image.

In return, the API adds one maintained NuGet dependency (`MailKit` plus
transitive `MimeKit.Core`) to track through updates and major API changes
(such as MailKit 5's `using MailKit;` extension method for `SendAsync`).
`CodeDelivery` must also map MailKit-specific exceptions, including
`NotSupportedException` when a server omits `STARTTLS`, to
`EMAIL_DELIVERY_FAILED`.

## Alternatives considered

- **Keep `System.Net.Mail.SmtpClient`:** avoids an extra dependency and works
  on port-587 STARTTLS relays, but remains officially discouraged, cannot use
  port-465 implicit TLS relays common among Russian mail providers, and gives
  weaker control over MIME headers and SMTP error diagnostics.
- **Add `MimeKit` meta-package (with `MimeKit.Cryptography`):** unnecessary
  here because the API does not sign, encrypt, or verify S/MIME, PGP, DKIM, or
  ARC messages; relying on `MailKit` alone keeps the footprint limited to
  `MimeKit.Core`.
- **Use a vendor HTTP email API:** couples authentication delivery to a single
  provider and diverges from the shared `MAIL__*` SMTP configuration used by
  the Python backend.
