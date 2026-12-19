# FanFan — .NET migration plan

## 1. Objective

Rebuild the backend from scratch using C# and ASP.NET Core 11. Preserve existing product functionality, business rules and security guarantees.

Develop alongside the Python backend in `backend-dotnet/`. Prepare for a fresh production deployment for the next festival. Use Python as the behavioral reference throughout development.

**Adopt selective API compatibility.** Preserve existing frontend contracts by default. Introduce breaking changes when they meaningfully simplify implementation, improve correctness or provide product value. Update affected frontend consumers in the same change.

Complete each batch when its acceptance criteria pass. Deploy after full feature parity and production readiness verification.

## 2. Technology stack

| Area            | Technology                                                     |
| --------------- | -------------------------------------------------------------- |
| Runtime         | .NET 11, C# 15                                                 |
| API             | ASP.NET Core Minimal APIs                                      |
| Database        | PostgreSQL, EF Core 11, Npgsql                                 |
| Authentication  | ASP.NET Core cookie authentication, Identity components        |
| Background jobs | Wolverine 7 with PostgreSQL                                    |
| Realtime        | Server-Sent Events, PostgreSQL `LISTEN/NOTIFY`                 |
| Serialization   | System.Text.Json                                               |
| OpenAPI         | Microsoft.AspNetCore.OpenApi                                   |
| Configuration   | ASP.NET Core configuration and Options pattern                 |
| Backend testing | xUnit, WebApplicationFactory, Testcontainers                   |
| Frontend        | Existing SvelteKit application and generated TypeScript client |
| E2E testing     | Playwright                                                     |
| Deployment      | Docker Compose, Caddy                                          |

## 3. Engineering principles

- Prefer framework defaults, official libraries and established .NET conventions.
- Choose the simplest implementation that satisfies current requirements. Optimize based on measurements.
- Organize code by feature. Keep business rules explicit and independently testable.
- Use dependency injection, direct `DbContext` access and ordinary C# services.
- Introduce abstractions only for existing problems. Avoid generic repositories, custom units of work, MediatR, AutoMapper and unnecessary architectural layers.
- Use Wolverine exclusively for asynchronous work.
- Research current official documentation before introducing dependencies or unfamiliar patterns.
- Preserve existing UX and avoid unrelated redesigns or feature development.

## 4. Project structure

```text
backend-dotnet/
├── FanFan.slnx
├── FanFan.Api/
│   ├── Features/
│   │   ├── Auth/
│   │   ├── Users/
│   │   ├── Schedule/
│   │   ├── Tickets/
│   │   ├── Voting/
│   │   ├── Quest/
│   │   ├── Notifications/
│   │   ├── Feedback/
│   │   └── Settings/
│   ├── Bootstrap/
│   ├── Cli/
│   ├── Common/
│   ├── Configuration/
│   ├── Jobs/
│   ├── Data/
│   │   ├── Configurations/
│   │   ├── Entities/
│   │   └── Migrations/
│   ├── Integrations/
│   ├── Program.cs
│   └── appsettings.json
├── Dockerfile
├── FanFan.Tests/
├── Directory.Packages.props
└── global.json
```

Start with one application project and one test project. Keep endpoints, DTOs, services and job handlers close to their respective features.

## 5. API compatibility strategy

### Preserve by default

| Contract                  | Approach                                   |
| ------------------------- | ------------------------------------------ |
| Routes and HTTP methods   | Existing paths and methods                 |
| JSON properties           | `JsonNamingPolicy.SnakeCaseLower`          |
| Operation IDs             | Explicit endpoint names                    |
| Request and response DTOs | Equivalent structures and semantics        |
| Enums                     | Existing serialized values                 |
| Dates and timestamps      | Existing formats and timezone behavior     |
| Application errors        | Problem Details with stable error codes    |
| Authentication            | Existing browser and session behavior      |
| SSE                       | Existing event names and payloads          |
| Offline operations        | Existing idempotency and account isolation |

### Redesign freely

Use idiomatic .NET conventions for application architecture, internal services, database schema, dependency injection, configuration, background processing, logging, observability, deployment, developer tooling and tests.

### Evaluate individually

- Validation error formats and HTTP 400 versus 422.
- PATCH semantics, including omitted fields versus explicit nulls.
- Complex DTOs, redundant endpoints and inconsistent naming.
- OpenAPI schema names and generated types.
- Authentication implementation details.

When compatibility requires disproportionate complexity or prevents a meaningful improvement, document the reason for the change, update consumers and add regression tests.

### OpenAPI ownership

Keep the [existing OpenAPI specification](../shared/openapi/openapi.json) as the reference contract. Generate the .NET specification independently. Compare implemented operations for meaningful differences. Avoid byte-for-byte comparisons between framework-generated specifications.

Keep the existing generated frontend client wherever possible. For intentional changes, regenerate affected contracts without removing unmigrated operations. Never overwrite the complete client with one generated from a partial specification. Transfer OpenAPI ownership to .NET after completing the migration.

## 6. Database and authentication

### Database

Create a fresh PostgreSQL database using EF Core migrations and standard naming conventions. Start a new migration history independent of Alembic. Seed required system accounts, permissions and application settings.

Use database constraints to enforce integrity. Use PostgreSQL-specific migration SQL where required for schedule ordering, deferred uniqueness and voting integrity.

### Authentication

Use ASP.NET Core authentication with application-specific user entities and standalone Identity components where appropriate.

- Use Argon2id for new and changed passwords. Verify Python-generated hashes directly and leave them unchanged on login.
- Support passwordless accounts, email OTP and ALTCHA.
- Preserve Telegram and VK identities through `(provider, subject)` and numeric provider IDs.
- Keep OAuth login and linking intents separate. A failed link must never turn into a login.
- Support Cyrillic usernames and existing email normalization semantics.
- Revoke sessions server-side. Reject replayed cookies after logout.
- Preserve permission-based authorization and offline account-switch protection.

### User data compatibility

| Preserve                          | Start fresh                          |
| --------------------------------- | ------------------------------------ |
| User UUIDs and numbers            | Sessions and OTPs                    |
| Usernames and emails              | Tickets and festival activity        |
| Password hashes                   | Votes and favorites                  |
| OAuth identities                  | Quest history                        |
| Avatar seeds and profile settings | Notifications and push subscriptions |
| Roles and permissions             | Background jobs                      |
| Notification preferences          | Festival content                     |

**The operator will transfer user data manually using DBeaver.** Migration scripts, import utilities and production data handling are outside the implementation scope.

Use standard EF Core PascalCase table and column names with one-to-one column correspondence and compatible PostgreSQL data types. EF Core creates the destination tables (`Users`, `SocialIdentities`, `UserPermissions`). Bootstrap accounts (`system` with number `0` and `festengine-bot` with number `1`) stay outside the 6-digit user number range (`100000..999999`), allowing the operator to map `old_table_name -> new_table_name` in DBeaver without data conversion or conflicts.

1. Copy `users` to `Users` first. Preserve UUIDs, numbers, roles and `HashedPassword` (`hashed_password`) exactly, including nulls for passwordless accounts.
2. Copy `social_identities` to `SocialIdentities` with the original `UserId` (`user_id`), `Provider` (`provider`), `Subject` (`subject`) and `ProviderUserId` (`provider_user_id`). With the same OAuth apps configured, Telegram and VK sign-in must resolve to the original user UUID without relinking.
3. Optionally copy selected `user_permissions` rows to `UserPermissions` to retain individual grants. Review imported roles and grants before opening access to the new festival.

## 7. Background processing

Replace Procrastinate with Wolverine. Run background processing inside the ASP.NET Core application initially, using the same PostgreSQL instance.

| Requirement            | Implementation                                                   |
| ---------------------- | ---------------------------------------------------------------- |
| Transactional dispatch | EF Core transactional outbox                                     |
| Persistent jobs        | Durable local queues                                             |
| Periodic jobs          | Recurring cron messages                                          |
| Failure handling       | Retries and dead-letter storage                                  |
| Schedule processing    | Serialized processing with application-level ordering guarantees |
| Notification delivery  | Concurrent, idempotent batch processing                          |
| Recovery               | Durable inbox and delivery-state reconciliation                  |

Verify transaction rollback, restart recovery, delayed retries, ordering and duplicate delivery prevention before migrating notification workflows. Replace recovery queries that depend on Procrastinate tables. Keep PostgreSQL `LISTEN/NOTIFY` for realtime invalidation.

## 8. Frontend and external integrations

Keep the existing frontend architecture, design and user experience. Adapt frontend code where intentional API changes require it.

- Preserve Russian localization and meaningful validation messages.
- Maintain offline queries, queued mutations and idempotent replay. Invalidate incompatible persisted data when necessary.
- Preserve service worker and Web Push behavior.
- Verify API consumers outside the generated client.
- Preserve external OAuth callback URLs, webhook contracts and QR-code behavior.

Avoid permanent compatibility adapters and duplicate frontend implementations.

## 9. Implementation batches

Complete batches 1–3 in order. Once the shared infrastructure is stable, independent tasks from batches 4–6 can run in parallel. Verify ticket-dependent voting against batch 5 before closing batch 6. Finish all three before batch 7, then proceed through batch 10 in order.

Each batch includes tests, frontend verification and any necessary consumer changes. Mark a batch complete after its acceptance checks and independent review pass.

### Batch 1 — Foundation and API conventions

Inventory features, endpoints, business rules, jobs, integrations and operator commands. Assign each behavior to a batch. Set up the solution, EF Core migrations, configuration, logging, Docker, CI and test infrastructure. Establish serialization, validation, error handling and OpenAPI comparison using application settings and public configuration.

- [ ] The application starts with an empty database, CI passes and the existing frontend loads `GET /config` from .NET over real HTTP.

See the [inventory](INVENTORY.md) and [verification notes](README.md). Hosted CI and independent review remain open.

### Batch 2 — Authentication and user accounts

Implement the following tasks in order. Both login and confirmation OTP emails send synchronously so SMTP errors surface immediately as `502 EMAIL_DELIVERY_FAILED`; Wolverine background processing begins in Batch 3.

1. User entities, permissions, migrations and administrative bootstrap.
2. Argon2id hashing and verification of Python-generated hashes.
3. Cookie authentication and session revocation.
4. Authorization policies and offline account isolation.
5. Transactional email delivery.
6. Email OTP and CAPTCHA.
7. Telegram OAuth.
8. VK OAuth.
9. Account linking, profiles and preferences.
10. Integrated login and account management tests and independent review.

- [ ] All login methods and account workflows work through the frontend. After a direct copy of synthetic Python rows, password and OAuth sign-ins resolve to the original UUIDs, stored hashes remain unchanged, revoked cookies fail and authorization tests pass.

[Account integration tests](FanFan.Tests/Features/Auth/AccountTests.cs) cover legacy credentials,
revocation, account isolation, permissions, linking and profile changes.
[Provider tests](FanFan.Tests/Features/Auth/SocialProviderTests.cs) use synthetic responses.
The [browser check](README.md#check-the-frontend) covers email OTP and password
login. Verify live provider and SMTP configuration and obtain independent review
before closing this batch.

### Batch 3 — Background processing and realtime

Complete Wolverine persistence, transactional dispatch, scheduling, retries and recovery. Implement PostgreSQL notifications, SSE connections, heartbeats, frontend invalidation and graceful shutdown.

- [x] Rolled-back jobs never run, committed jobs survive restarts, retry and ordering tests pass, and the frontend receives live updates after reconnecting.

### Batch 4 — Schedule and stage management

Port schedule ordering, programme browsing, spreadsheet import, editing, reordering, stage management, change tracking and subscriptions.

- [ ] An organizer can import and edit the programme, change the current stage event and verify that visitors see live updates.

[Schedule integration tests](FanFan.Tests/Features/Schedule/ScheduleTests.cs) cover PostgreSQL
ordering, permissions, concurrent retries, undo, pagination, re-import and
subscription ownership. [Spreadsheet tests](FanFan.Tests/Features/Schedule/ScheduleSpreadsheetTests.cs)
check cell diagnostics. The [browser check](README.md#check-live-schedule-updates)
verified import, skip, undo and the current event in a separate visitor session.
A direct comparison with Python used the same template and checked public
entries, ETag revalidation, the current-event change and malformed uploads.
[Independent review](https://github.com/Arutemu64/fanapp/pull/1360#discussion_r4974912892)
found that Excel date serials could pass as integers. Regression tests now
cover built-in and custom date formats. Reminder delivery belongs to Batch 7.

### Batch 5 — Tickets and user administration

Implement ticket batches, linking and unlinking, user administration, roles, permissions, ticket-based access rules, TCloud synchronization and webhooks.

- [ ] Ticket and administration workflows pass end to end, including concurrent ticket claims and denied access.

[Ticket integration tests](FanFan.Tests/Features/Tickets/TicketTests.cs) cover UUIDv7 idempotent
batch creation, Crockford normalization, role elevation, `GET /me` ticket
details, concurrent claim races, escaped search pagination, event role mapping,
the constant-time webhook, legacy order-ID backfill, resale and revocation.
[User administration tests](FanFan.Tests/Features/Users/UserAdminTests.cs) cover `users:read`,
`users:manage` and superuser `*` separation, filtering, self-edit and wildcard
guards, and idempotent unlinking (preserving the user role as in Python; vote
deletion arrives in Batch 6). [Sync tests](FanFan.Tests/Features/Sync/TicketsCloudAndSyncTests.cs)
cover TicketsCloud retries, `POST /sync/tcloud` queueing, stale-run reaping,
active-run conflicts and the `sync tcloud` CLI command. Frontend verification
and independent review remain open.

### Batch 6 — Voting and quest

Port nominations, participants, Cosplay2 synchronization, voting windows, vote submission and cancellation, results, contest draws, quest awards, history and standings.

- [ ] Voting and quest rules hold under concurrent requests and offline retries. Eligibility matches the ticket and permission rules from batch 5.

[Voting tests](FanFan.Tests/Features/Voting/VotingTests.cs) cover voting status, public
nomination browsing, concurrent double-vote races, vote cancellation, ticket
unlink cleanup, time-range validation, dashboard leader tie-breaking, contest
draws and `voting:manage` checks. [Quest tests](FanFan.Tests/Features/Quest/QuestTests.cs)
cover disabled guards, prefix/number lookup with escaped LIKE patterns, UUIDv7
idempotent replays and conflict detection, leaderboard tie-breaking beyond the
top ten, keyset history and cancel windows for `quest:award` versus
`quest:manage`. [Cosplay2 sync tests](FanFan.Tests/Features/Sync/Cosplay2SyncTests.cs) cover
request filtering, deferrable uniqueness swaps, atomic vote movement and
conflict rollback, empty-participant retention and the `sync cosplay2` CLI
command. `RunSyncCommandHandler` resolves `SyncExecutor` from an explicit scope
so Wolverine codegen accepts typed `AddHttpClient` clients for both
TicketsCloud and Cosplay2. Quest notifications arrive in Batch 7. Frontend
verification and independent review remain open.

### Batch 7 — Notifications and messaging

Implement in-app notifications, broadcasts and cancellation, schedule reminders, preferences, Web Push and VAPID, Telegram and VK delivery, batching, retries and reconciliation.

- [ ] Only intended recipients receive notifications. Failure and recovery tests cover duplicate delivery prevention and out-of-order retries.

[Notification unit tests](FanFan.Tests/Features/Notifications/NotificationUnitTests.cs) cover HTML
sanitization, plain and VK text formatting, Russian plurals, deterministic
UUIDv5 IDs, `Lib.Net.Http.WebPush` `aes128gcm` and VAPID ES256 headers, push
endpoint SSRF guards, reminder timing and wait rounding. [Notification
integration tests](FanFan.Tests/Features/Notifications/NotificationTests.cs) cover feed keyset pagination, unread
counts, user-scoped read marking, role-targeted broadcasts with UUIDv7 replay
and conflict detection, cancellation, test cooldowns, push subscription
ownership, messenger activation with cooldowns, delivery worker retries,
recovery sweeps, revoked-channel shutdown, schedule change and quest award
notifications, undo retraction, and recipient-scoped SSE `notification_created`
events. Live Web Push, Telegram and VK credentials, frontend verification and
independent review remain open.

### Batch 8 — External integrations and remaining features

Complete FestEngine stage automation, outstanding synchronization workflows, feedback, remaining settings, administrative commands, retention and cleanup. Reconcile the implementation with the batch 1 inventory.

- [ ] Every inventoried feature has a verified counterpart, including external integrations and operator workflows.

[Feedback tests](FanFan.Tests/Features/Feedback/FeedbackTests.cs) cover authenticated
submission, UUIDv7 idempotent replays, conflict detection (`FEEDBACK_ALREADY_EXISTS`),
exact text preservation, `feedback:read` guards and keyset pagination.
[FestEngine tests](FanFan.Tests/Features/Schedule/FestEngineTests.cs) cover Standard Webhooks
HMAC verification with integer-second timestamps, key rotation, skew rejection,
cue staleness, `@festengine-bot` stage actions (`set_current`, `skip`, `unskip`,
`move`, `unmove`) and missing `schedule:manage` rejection.
[Retention and CLI tests](FanFan.Tests/Features/Maintenance/RetentionAndCliTests.cs) cover
expired auth/state cleanup (`AuthSessions`, `AuthCodes`, `RateLimits`, `Cooldowns`),
30-day notification retention, idempotent `demo seed`, `generate-vapid` and `doctor`.
Recurring jobs now run in the configured `Timezone` with five-field cron validation,
and Wolverine 7 expires dead letters after 7 days. Reconciliation against
[INVENTORY.md](INVENTORY.md) matches 80/80 OpenAPI operations, 77/77 error codes
and 14/14 permissions. Live FestEngine webhook testing, frontend verification and
independent review remain open.

### Batch 9 — Full-stack verification

Finish frontend adaptation, review intentional API differences and transfer OpenAPI generation ownership to .NET. Run unmocked browser regressions, offline and cache checks, authentication and authorization review, load tests and failure recovery scenarios.

- [ ] The complete application passes acceptance tests without a running Python backend. The generated client and .NET specification agree.

### Batch 10 — Deployment and retirement

Finalize production containers, Caddy, secrets, persistent storage, fresh database initialization and operational commands. Rehearse deployment, preflight checks, backup and restore. Update documentation, CI and developer tooling. Retire Python only after production acceptance.

- [ ] The application builds, deploys and operates independently of the Python backend.

## 10. Testing strategy

Establish testing infrastructure in batch 1. Use existing Python tests to discover required behavior. Test observable outcomes as each feature moves to .NET.

- Unit tests for business rules and transformations.
- Integration tests against real PostgreSQL using Testcontainers.
- HTTP integration tests using WebApplicationFactory.
- Semantic OpenAPI checks and comparative HTTP tests against Python using equivalent synthetic fixtures.
- Unmocked Playwright tests against the frontend and .NET backend from the first vertical slice. Existing mocked frontend tests alone cannot establish compatibility.
- Synthetic Python rows for password, passwordless and linked OAuth accounts. Test sign-in with only the two required tables populated and verify individual grants separately.
- Concurrency tests for voting, ticket assignment and background processing.
- Failure-recovery tests for notifications and external integrations.
- Production-like resource and deployment testing.

## 11. Deployment and operations

Verify production constraints early.

- Authentication and Data Protection key persistence.
- Read-only container compatibility.
- Wolverine startup and graceful shutdown with active SSE connections.
- Memory usage during concurrent Argon2id verification.
- PostgreSQL connection usage.
- Docker secrets and file permissions.
- Reverse proxy behavior and public URL generation.
- Administrative CLI commands and deployment preflight.
- Backup and restore procedures.

Keep the previous complete Python backend and frontend release deployable until acceptance. The fresh deployment requires no production dual writes, live database synchronization or zero-downtime migration.

## 12. AI-assisted development workflow

Maintain one parent GitHub issue for the roadmap. Break each batch into child issues when its prerequisites pass. Keep each agent session focused on one task and each pull request limited to one coherent change.

Track task evidence in GitHub Issues and batch progress in section 9. Have an independent model review each batch before closing it. Use this template for child issues.

```markdown
## Objective
Observable outcome.

## Reference implementation
Relevant Python files, tests and documentation.

## Scope
Required changes and explicit exclusions.

## Compatibility
Contracts to preserve and justified breaking changes.

## Acceptance criteria
Expected behavior and edge cases.

## Verification
Commands and expected results.

## Handoff
Completed work, evidence and remaining issues.
```

For every task, inspect existing behavior and relevant documentation, research current framework recommendations and identify business invariants. Implement the smallest complete feature. Update consumers when justified, run relevant checks and tests, update documentation and record verification evidence.

Record expensive-to-reverse architectural decisions in ADRs. Keep progress recoverable across agent sessions.

## 13. Definition of done

- [x] Existing feature inventory completed.
- [ ] Frontend works with the new backend.
- [ ] Intentional API changes documented and tested.
- [ ] Direct DBeaver transfer of users and linked identities verified with synthetic data.
- [ ] Authorization and session security verified.
- [ ] Fresh EF Core migrations succeed.
- [ ] Background processing survives failures and restarts.
- [ ] Offline functionality and realtime updates verified.
- [ ] External integrations and administrative operations verified.
- [ ] Unmocked end-to-end tests pass.
- [ ] Production resource usage and deployment verified.
- [ ] Documentation, developer tooling and CI updated.
- [ ] Python backend retired after acceptance.

## References

- [Microsoft — Incremental system replacement](https://learn.microsoft.com/en-us/azure/architecture/patterns/strangler-fig)
- [Microsoft — ASP.NET Core API recommendations](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/apis?view=aspnetcore-11.0)
- [Microsoft — System.Text.Json naming policies](https://learn.microsoft.com/en-us/dotnet/standard/serialization/system-text-json/customize-properties)
- [Microsoft — EF Core migrations](https://learn.microsoft.com/en-us/ef/core/managing-schemas/migrations/applying)
- [Google — API compatibility guidelines](https://google.aip.dev/180)
- [Wolverine — Transactional outbox](https://wolverinefx.net/guide/durability/efcore/outbox-and-inbox.html)
- [Wolverine — Recurring messages](https://wolverinefx.net/guide/messaging/recurring)
- [OpenAI — Executable implementation plans](https://developers.openai.com/cookbook/articles/codex_exec_plans)
- [Anthropic — Effective harnesses for long-running agents](https://www.anthropic.com/engineering/effective-harnesses-for-long-running-agents)
