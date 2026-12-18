# ADR-0059: Verify transferred credentials in the .NET API

- **Status:** Proposed
- **Date:** 2026-12-17
- **Deciders:** FanFan maintainers

## Context

Transferred accounts can have a Python Argon2id password hash, social
identities or no password. A provider's delivery address can differ from
its stable login subject. The browser must lose access after logout, and
proof-of-work challenges, rate limits and Data Protection keys must survive
process restarts.

## Decision

Use Sodium.Core for [libsodium verification](https://doc.libsodium.org/password_hashing/default_phf).
Preserve Python hashes byte for byte on login. Use Argon2id for new and changed
passwords, including organizer bootstrap. Serialize hashing and verification
within each API process to bound concurrent memory use.
Store SHA-256 digests of opaque session cookies, rate-limit buckets, cooldowns
and ASP.NET Core Data Protection keys in PostgreSQL. Issue stateless HMAC-SHA256
ALTCHA v2 challenges (`Altcha:HmacKey`) and record verified challenge signatures
as single-use replay tokens.

Use Microsoft IdentityModel to validate Telegram signatures, issuer, audience,
expiry and nonce against [Telegram discovery metadata](https://oauth.telegram.org/.well-known/openid-configuration).
Pin Microsoft.Bcl.Cryptography to the [patched release](https://github.com/advisories/GHSA-jhxf-6qff-p2jg).
Use VK's authenticated user info response. Keep provider subjects separate
from numeric IDs as described in [ADR-0012](0012-single-oauth-callback-keyed-on-the-oidc-subject.md).

## Consequences

The runtime image needs libsodium for password operations. Session authentication,
rate limits and OAuth state cookies survive container restarts without local disk
volumes. SMTP delivery runs synchronously in the request so the caller receives
`502 EMAIL_DELIVERY_FAILED` and can retry immediately when the relay fails.
