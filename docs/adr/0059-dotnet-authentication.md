# ADR-0059: Verify transferred credentials in the .NET API

- **Status:** Proposed
- **Date:** 2026-12-17

## Context

Transferred accounts can have a Python Argon2id password hash, social
identities or no password. A provider's delivery address can differ from
its stable login subject. The browser must lose access after logout.

## Decision

Use Sodium.Core for [libsodium verification](https://doc.libsodium.org/password_hashing/default_phf).
Upgrade successful credentials with ASP.NET Core Identity's password hasher.
Store a digest of each random session cookie in PostgreSQL. Read permissions
from the current account and revoke sessions in the database.

Use Microsoft IdentityModel to validate Telegram signatures, issuer, audience,
expiry and nonce against [Telegram discovery metadata](https://oauth.telegram.org/.well-known/openid-configuration).
Pin Microsoft.Bcl.Cryptography to the [patched release](https://github.com/advisories/GHSA-jhxf-6qff-p2jg).
Use VK's authenticated user info response. Keep provider subjects separate
from numeric IDs as described in [ADR-0012](0012-single-oauth-callback-keyed-on-the-oidc-subject.md).

## Consequences

The runtime image needs libsodium for legacy accounts. Protect and persist the
ASP.NET Core Data Protection keys across restarts. Session authentication reads
PostgreSQL on each authenticated request. SMTP delivery runs in the request so
the user can retry immediately when the relay fails.
