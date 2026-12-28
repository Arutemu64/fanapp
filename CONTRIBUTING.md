# Contributing

Thanks for helping with the FAN FAN companion app. This is the short version
for humans; the canonical, detailed rules live in [`AGENTS.md`](AGENTS.md) and
the guides under [`docs/`](docs/). **Where this file and `AGENTS.md` disagree,
`AGENTS.md` wins** — it's the source of truth, and this page only points at it.

## Getting started

Follow the [README quickstart](README.md#getting-started) to install the tools and
start the full stack in Docker. To install the optional [prek](https://prek.j178.dev/) Git hooks, run
`just setup-hooks`. Commit hooks lint staged files and check shared tool versions.
Review and stage any formatting fixes before retrying.
Push hooks run `just backend-check` for backend changes and `pnpm check` for frontend
Svelte or TypeScript changes. CI runs the full checks for each affected area.
CI scans pushed commits for secrets.

For runtime Svelte inspection in the browser or through MCP, see
[Svelte DevTools](.agents/context/agent-tooling.md#svelte-runtime-diagnostics).

### Run app processes on the host

Use `just backend-dev` to run the API and PostgreSQL in Compose and
`just frontend-dev` for the host frontend. For a host API, follow the
[standalone instructions](backend/README.md#run-the-api-without-docker-compose).

### Local configuration

Run `just setup` for host dependencies and configuration.
For Docker development, `just dev` handles first-run setup. [Local credentials](backend/CONFIGURATION.md#local-credentials)
explains how to restore an existing configuration. Run `just doctor` to validate it.

## Editor setup

Install the workspace recommendations and open [FanFan.slnx](backend/FanFan.slnx)
in C# Dev Kit. Use the workspace TypeScript version in VS Code.

## Finding and maintaining commands

Run `just` for recipes. Keep [CI](.github/workflows/ci.yml) and the [verification matrix](docs/testing.md)
in sync with [justfile](justfile). Run `just --fmt` after editing recipes.

## Before you push

Use `just backend-format`, `just frontend-format` and `just root-format` for formatting.
Run the applicable checks in the [verification matrix](docs/testing.md#verification-matrix).

## Documentation

Keep each procedure in one [task guide](docs/README.md). Link to it from
other entry points. Keep temporary research in the issue or PR and record
[significant decisions](docs/adr/README.md#when-to-write-an-adr) with the change.

## Language

User-facing copy is **Russian**; code, comments, docs, and issues/PRs are
**English**. See the language rule in [`AGENTS.md`](AGENTS.md).

## Commits & pull requests

- We **squash-merge**, so the **PR title** _is_ the commit that lands on `main`.
  It's linted as Conventional Commits — `type(scope): subject` with a lowercase
  subject — by CI. Allowed types and scopes are in the
  [title workflow](.github/workflows/pr-title.yml).
- Open the PR against `main`, fill in the
  [PR template](.github/pull_request_template.md), and link the issue with
  `Closes #123`.
- Deferring something? Leave a self-explaining `TODO`, or open an issue if it's
  cross-cutting or needs design — the promotion rule is in `AGENTS.md`.

## Reporting bugs & requesting features

Use the [issue forms](.github/ISSUE_TEMPLATE/). Please **don't** file security
problems as public issues — follow [`SECURITY.md`](SECURITY.md) instead.
