# Authentication and accounts

[Auth](../../backend/FanFan.Api/Features/Auth/) verifies credentials, runs OAuth flows and
manages sessions. [Users](../../backend/FanFan.Api/Features/Users/) owns registration,
social account links, profiles, preferences and administration. Both features
map routes on the authorized `/me` group in [Program.cs](../../backend/FanFan.Api/Program.cs).

Auth calls [UserRegistrationService](../../backend/FanFan.Api/Features/Users/UserRegistrationService.cs)
for email sign-in and passes verified provider identities to
[SocialAccountService](../../backend/FanFan.Api/Features/Users/SocialAccountService.cs).
A new account, its verified identity and its first session share a transaction.
Requesting a login code leaves the address available until verification. A code
for a new address cannot sign in to an account linked after issuance.

- Browser writes require the [client header](../api.md#browser-authentication).
  Password login takes JSON. Successful login clears the account attempt counter
  and leaves the shared IP limit in effect.
- A session renews for up to 30 days by default, with an absolute limit of 90 days
  from login. A password, email or provider change replaces the current cookie
  and revokes other sessions in the same transaction. The new session retains
  the original login time. Live streams check the session before each private
  notification and at each heartbeat.
- Sign in within the last 15 minutes to add or change an email, link or unlink
  a provider, or set a first password. Confirm email and provider links in the
  initiating session. Removing a provider requires an email or another enabled provider.
- Passwords require an email. To replace a password, provide the current password
  or sign in with a code sent to the account email within the last 15 minutes.
  Credential changes clear this recovery permission.
- New passwords need 15 to 128 characters. The API and operator CLI reject repeated
  patterns, selected common sequences and exact email or username matches.
  The local checks do not cover all breached passwords.

See [session design](../adr/0059-dotnet-authentication.md) and
[login configuration](../../backend/CONFIGURATION.md#configure-login).

## Read the current user

Inject the scoped `CurrentUserProvider` from `FanFan.Api.Common.Identity`.
Use `RequireId()` or `RequireUser()` for authenticated operations. Both raise
`USER_NOT_AUTHENTICATED` (401) for anonymous callers. Use `Id` or `User` when
anonymous access is allowed. The provider reuses the tracked account loaded
during cookie authentication. `SessionService` clears the identity on logout
and before each authentication attempt. Keep authorization policies on the endpoints.

## Permissions

[UserAdminEndpoints](../../backend/FanFan.Api/Features/Users/UserAdminEndpoints.cs)
separates `users:read`, `users:manage` (role changes and idempotent ticket
unlink) and `*` (granting and revoking non-wildcard permissions). Unlinking
leaves the user's role unchanged.
New accounts receive a random six-digit user number. See
[organizer setup](../deployment/operations.md#create-an-organizer-and-manage-permissions)
for CLI commands.
