# Authentication and OpenAPI on ASP.NET Core

Reviewed [main at 3b391fda](https://github.com/Arutemu64/fanapp/commit/3b391fdac24111fdf8a81186450bf08104ad1386) on 20 December 2026.
[PR #1383](https://github.com/Arutemu64/fanapp/pull/1383) promoted the .NET
backend and removed the Python comparison. The recommendation below assumes
a [fresh festival database](https://github.com/Arutemu64/fanapp/blob/3b391fdac24111fdf8a81186450bf08104ad1386/docs/adr/0064-aspnet-deployment.md). It stands even
if no previous accounts are imported.

This review describes the baseline at that commit. For the implemented changes,
see the [account and session rules](../../backend/README.md#authentication-and-accounts)
and [API integration guide](../api.md#api-contract-and-generation).
The password policy uses a small local list of common patterns. A comprehensive
check against known breached passwords remains open.

[Mobile password recovery after an email-code login](../assets/auth-recovery.png)

## Should Fanapp adopt ASP.NET Core Identity?

**Keep the current ASP.NET Core authentication scheme.**
[SessionAuthenticationHandler](https://github.com/Arutemu64/fanapp/blob/3b391fdac24111fdf8a81186450bf08104ad1386/backend/FanFan.Api/Features/Auth/SessionAuthenticationHandler.cs)
already builds claims from the account and permissions that
[SessionService](https://github.com/Arutemu64/fanapp/blob/3b391fdac24111fdf8a81186450bf08104ad1386/backend/FanFan.Api/Features/Auth/SessionService.cs)
loads for each request. Deleting a session invalidates a copied cookie on
the next request.

Microsoft recommends [cookies for browser apps](https://learn.microsoft.com/en-us/aspnet/core/security/authentication/identity-api-authorization?view=aspnetcore-11.0).
Its [standalone cookie handler](https://learn.microsoft.com/en-us/aspnet/core/security/authentication/cookie?view=aspnetcore-11.0)
works without Identity. Switching to protected cookie tickets would still
require server checks such as `ValidatePrincipal` to preserve immediate
revocation. Identity's [security stamp interval](https://learn.microsoft.com/en-us/dotnet/api/microsoft.aspnetcore.identity.securitystampvalidatoroptions.validationinterval?view=aspnetcore-11.0)
defaults to 30 minutes.

**Consider Identity services if Fanapp needs standard account management.**
[`AddIdentityCore<TUser>`](https://github.com/dotnet/aspnetcore/blob/v11.0.0/src/Identity/Extensions.Core/src/IdentityServiceCollectionExtensions.cs)
provides `UserManager` independently of routes. Keeping the schema would
require [store interfaces](https://learn.microsoft.com/en-us/aspnet/core/security/authentication/identity-custom-storage-providers?view=aspnetcore-11.0)
for the features used. The [default hasher](https://github.com/dotnet/aspnetcore/blob/v11.0.0/src/Identity/Extensions.Core/src/PasswordHasher.cs)
uses PBKDF2. Using [Argon2id](https://github.com/Arutemu64/fanapp/blob/3b391fdac24111fdf8a81186450bf08104ad1386/backend/FanFan.Api/Features/Auth/Argon2idHasher.cs)
would require a custom [synchronous hasher](https://github.com/dotnet/aspnetcore/blob/v11.0.0/src/Identity/Extensions.Core/src/IPasswordHasher.cs)
or keeping password verification outside Identity. Preserve the existing
[memory limit on concurrent hashes](https://github.com/Arutemu64/fanapp/blob/3b391fdac24111fdf8a81186450bf08104ad1386/backend/FanFan.Api/Features/Auth/Argon2idHasher.cs).

**Skip the built-in routes.** [`MapIdentityApi`](https://learn.microsoft.com/en-us/aspnet/core/security/authentication/identity-api-authorization?view=aspnetcore-11.0)
offers password registration, recovery and two-factor authentication.
Its login requires a password. Fanapp would still own
[passwordless email codes](https://github.com/Arutemu64/fanapp/blob/3b391fdac24111fdf8a81186450bf08104ad1386/backend/FanFan.Api/Features/Auth/AuthEndpoints.cs)
and [Telegram and VK account linking](https://github.com/Arutemu64/fanapp/blob/3b391fdac24111fdf8a81186450bf08104ad1386/backend/FanFan.Api/Features/Auth/SocialAuthService.cs).

## What should change first?

### Require fresh proof before changing sign-in methods

[EmailCodeService](https://github.com/Arutemu64/fanapp/blob/3b391fdac24111fdf8a81186450bf08104ad1386/backend/FanFan.Api/Features/Auth/EmailCodeService.cs)
confirms control of the new address. The existing session is the only evidence
of control of the old account. Email changes leave other sessions active.
[PasswordAuthService](https://github.com/Arutemu64/fanapp/blob/3b391fdac24111fdf8a81186450bf08104ad1386/backend/FanFan.Api/Features/Auth/PasswordAuthService.cs)
checks the old password only when one exists and already replaces all sessions
after a change. Provider linking checks the initiating user ID.

Require recent proof from an existing method before changing email, setting a
first password or linking or unlinking a provider. Bind that proof to the
session, action and target. For a provider-only account, verify the same
provider subject again. For an email change, verify the old address when
available, confirm the new address separately and notify the old one.
Rotate the current session, revoke the others and invalidate pending changes.
Test that a stale session and a code issued before a credential change fail.
See [OWASP authentication guidance](https://cheatsheetseries.owasp.org/cheatsheets/Authentication_Cheat_Sheet.html).

### Keep revocation effective on open event streams

[LiveEvents](https://github.com/Arutemu64/fanapp/blob/3b391fdac24111fdf8a81186450bf08104ad1386/backend/FanFan.Api/Features/Realtime/LiveEvents.cs)
captures the user ID at connection time and delivers notification bodies by
user ID. Deleting the session stops the next HTTP request. An already open
stream has no session check. [Session](https://github.com/Arutemu64/fanapp/blob/3b391fdac24111fdf8a81186450bf08104ad1386/frontend/src/lib/services/session.ts)
restarts its own stream on logout, which cannot close another device's stream.

Bind authenticated streams to the session and check validity before private
delivery. Disconnect on expiry or revocation across instances. Test with two
devices, keeping one stream open while revoking its session from the other.
Preserve guest schedule updates. Set an absolute session lifetime as well as
the current [30-day renewable expiry](https://github.com/Arutemu64/fanapp/blob/3b391fdac24111fdf8a81186450bf08104ad1386/backend/FanFan.Api/appsettings.json).
Require fresh authentication for elevated grants. See
[OWASP session management](https://cheatsheetseries.owasp.org/cheatsheets/Session_Management_Cheat_Sheet.html).

### Create visitors only after email verification

`RequestLoginCodeAsync` calls
[GetOrCreateVisitorByEmailAsync](https://github.com/Arutemu64/fanapp/blob/3b391fdac24111fdf8a81186450bf08104ad1386/backend/FanFan.Api/Features/Users/UserRegistrationService.cs)
before sending mail. A typo, an abandoned challenge or a failed delivery can
reserve an email and permanent user number. The same address then looks
taken to a social user trying to add it.

Store a pending challenge. For existing accounts retain the user ID and
recheck the email under lock. For a new address, create the visitor and session
after successful consumption in one transaction. If another account claimed
the address meanwhile, require a fresh challenge. Never merge accounts from
an email match alone. Preserve single use, resend budgets and the address
change race covered by [AccountTests](https://github.com/Arutemu64/fanapp/blob/3b391fdac24111fdf8a81186450bf08104ad1386/backend/FanFan.Tests/Features/Auth/AccountTests.cs).

## Simplify the browser flow

- **Describe usable sign-in methods in `GET /me`.** Today the
  [profile](https://github.com/Arutemu64/fanapp/blob/3b391fdac24111fdf8a81186450bf08104ad1386/frontend/src/routes/%28app%29/%28protected%29/profile/components/SignInMethods.svelte)
  offers password setup without an email, although password login needs email.
  The [unlink button](https://github.com/Arutemu64/fanapp/blob/3b391fdac24111fdf8a81186450bf08104ad1386/frontend/src/routes/%28app%29/%28protected%29/profile/components/SocialConnectionRow.svelte)
  requires email even with two linked providers.
  [SocialAccountService](https://github.com/Arutemu64/fanapp/blob/3b391fdac24111fdf8a81186450bf08104ad1386/backend/FanFan.Api/Features/Users/SocialAccountService.cs)
  counts all links, including disabled providers. Compute whether each provider
  can be removed from the remaining **enabled** methods. Enforce it under the
  account lock. Ask users to add an email before setting a password. Distinguish
  first setup from changing or recovering an existing password.
- **Use JSON for password login.** Replace the handwritten
  [form reader](https://github.com/Arutemu64/fanapp/blob/3b391fdac24111fdf8a81186450bf08104ad1386/backend/FanFan.Api/Features/Auth/LoginFormReader.cs)
  with the standard JSON input path. Keep normalization, generic errors and
  `204` plus an HttpOnly cookie. Initiate account linking with a protected
  POST that returns the provider URL. Keep the provider callback GET, PKCE,
  state, Telegram nonce, issuer-specific redirect URIs and the
  [login versus linking distinction](https://github.com/Arutemu64/fanapp/blob/3b391fdac24111fdf8a81186450bf08104ad1386/docs/adr/0012-single-oauth-callback-keyed-on-the-oidc-subject.md).
  See [RFC 9700](https://www.rfc-editor.org/rfc/rfc9700.html#section-2.1).
- **Make browser write protection explicit.** The
  [pipeline](https://github.com/Arutemu64/fanapp/blob/3b391fdac24111fdf8a81186450bf08104ad1386/backend/FanFan.Api/Bootstrap/HttpPipelineRegistration.cs)
  checks Origin when present. Require a custom header on browser API writes,
  including login and logout, with tightly scoped credentialed CORS. Set it
  centrally in the client and cover multipart requests and offline retries.
  Keep signed webhooks separate. Test foreign origins and missing headers.
  [ASP.NET Core 11 automatic CSRF checks](https://learn.microsoft.com/en-us/aspnet/core/security/anti-request-forgery?view=aspnetcore-11.0)
  depend on endpoint metadata and form handling. JSON alone gives no such
  guarantee. See [OWASP CSRF guidance](https://cheatsheetseries.owasp.org/cheatsheets/Cross-Site_Request_Forgery_Prevention_Cheat_Sheet.html).
- **Keep access rules independent of login.** Preserve
  [festival roles and individual permissions](https://github.com/Arutemu64/fanapp/blob/3b391fdac24111fdf8a81186450bf08104ad1386/GLOSSARY.md#roles),
  wildcard and self-change guards, `401` versus `403`, the
  [offline write owner check](https://github.com/Arutemu64/fanapp/blob/3b391fdac24111fdf8a81186450bf08104ad1386/backend/FanFan.Api/Common/Http/HttpMiddlewares.cs)
  and [pending logout](https://github.com/Arutemu64/fanapp/blob/3b391fdac24111fdf8a81186450bf08104ad1386/frontend/src/lib/services/identity.ts).
  Include an account switch with queued writes and a cached profile in browser tests.

## Password and staff policy

[Password login](https://github.com/Arutemu64/fanapp/blob/3b391fdac24111fdf8a81186450bf08104ad1386/backend/FanFan.Api/Features/Auth/PasswordAuthService.cs)
clears both the email and shared IP counters on success. Reset only the account's
failure budget. Keep a separate network abuse limit that one success cannot
erase. Test multiple accounts behind the same venue network before setting limits.

Keep Argon2id at 64 MiB and three passes for new passwords, above
[OWASP's minimum](https://cheatsheetseries.owasp.org/cheatsheets/Password_Storage_Cheat_Sheet.html).
For new single-factor passwords, raise the minimum from 10 to 15 characters,
retain the 128 maximum and screen against common or compromised passwords.
Apply the same policy in the [API](https://github.com/Arutemu64/fanapp/blob/3b391fdac24111fdf8a81186450bf08104ad1386/backend/FanFan.Api/Features/Auth/AuthDtos.cs),
[organizer CLI](https://github.com/Arutemu64/fanapp/blob/3b391fdac24111fdf8a81186450bf08104ad1386/backend/FanFan.Api/Cli/UserCommands.cs) and
[form](https://github.com/Arutemu64/fanapp/blob/3b391fdac24111fdf8a81186450bf08104ad1386/frontend/src/routes/%28app%29/%28protected%29/profile/components/ChangePasswordForm.svelte).
Continue verifying existing passwords. Treat email codes as a convenience for
visitors. For sensitive grants, require stronger proof such as a passkey and
cover recovery and alternate login paths too. Email alone cannot satisfy that
requirement. [NIST SP 800-63B-4 §§3.1.1 and 3.1.3](https://pages.nist.gov/800-63-4/sp800-63b.html)
provides a benchmark for these recommendations.

## Should the current OpenAPI test stay?

**Keep [PublishedDocumentMatchesTheApi](https://github.com/Arutemu64/fanapp/blob/3b391fdac24111fdf8a81186450bf08104ad1386/backend/FanFan.Tests/Contracts/OpenApiContractTests.cs).**
It loads ASP.NET Core's development document, removes the host-specific
`servers` field and compares the parsed JSON with the committed
[OpenAPI file](https://github.com/Arutemu64/fanapp/blob/3b391fdac24111fdf8a81186450bf08104ad1386/shared/openapi/openapi.json). The old Python parity test
is already gone. These checks cover separate failure modes.

| Check                                                                                                                                         | What can go wrong                                                       |
| --------------------------------------------------------------------------------------------------------------------------------------------- | ----------------------------------------------------------------------- |
| `PublishedDocumentMatchesTheApi`                                                                                                              | An endpoint changes while the committed document stays stale.           |
| [`pnpm generate-api:check`](https://github.com/Arutemu64/fanapp/blob/3b391fdac24111fdf8a81186450bf08104ad1386/frontend/scripts/check-api.mjs) | The document changes while the committed TypeScript client stays stale. |
| `pnpm check`                                                                                                                                  | Application code still expects the old client types.                    |
| HTTP integration tests                                                                                                                        | The API returns a response its own metadata omits.                      |

**Fix the regeneration instruction.** The assertion recommends
`just frontend-generate-api`. That [recipe](https://github.com/Arutemu64/fanapp/blob/3b391fdac24111fdf8a81186450bf08104ad1386/justfile) invokes Hey API
on the [existing file](https://github.com/Arutemu64/fanapp/blob/3b391fdac24111fdf8a81186450bf08104ad1386/frontend/openapi-ts.config.ts). It cannot refresh
the schema. Add a dedicated .NET export command that removes `servers`, run
it before generating the client and point the assertion and [API guide](https://github.com/Arutemu64/fanapp/blob/3b391fdac24111fdf8a81186450bf08104ad1386/docs/api.md)
at that command. Keep the CI check read-only or fail on a generated diff.
If CI later exports from .NET and checks the committed document directly,
remove the redundant snapshot test in the same change.

**Test actual rate limiting separately.** The
[password change service](https://github.com/Arutemu64/fanapp/blob/3b391fdac24111fdf8a81186450bf08104ad1386/backend/FanFan.Api/Features/Auth/PasswordAuthService.cs)
uses [a limiter](https://github.com/Arutemu64/fanapp/blob/3b391fdac24111fdf8a81186450bf08104ad1386/backend/FanFan.Api/Common/ExpiringStateStore.cs) that can
return [429](https://github.com/Arutemu64/fanapp/blob/3b391fdac24111fdf8a81186450bf08104ad1386/backend/FanFan.Api/Common/Errors/AppException.cs) with
[`Retry-After`](https://github.com/Arutemu64/fanapp/blob/3b391fdac24111fdf8a81186450bf08104ad1386/backend/FanFan.Api/Common/Errors/ProblemResponseWriter.cs).
[AuthResponses](https://github.com/Arutemu64/fanapp/blob/3b391fdac24111fdf8a81186450bf08104ad1386/backend/FanFan.Api/Features/Auth/AuthResponses.cs) and
the published `POST /me/password` schema omit that explicit response.
Add the metadata and verify the status, error code and header through HTTP.
The snapshot alone can agree with incomplete metadata.

## Verification on 3b391fda

The .NET Release build passed with zero warnings. All 24 focused backend tests
passed, including the current OpenAPI snapshot. The shared document contained
80 operations. Client regeneration produced no tracked changes. Both
`pnpm generate-api:check` and `pnpm check` passed, along with 42 frontend
auth and session tests. No schema adjustments were needed. The review did
not exercise live OAuth providers, SMTP delivery or browser journeys.
