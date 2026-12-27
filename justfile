set default-list

dev_compose := 'LOCAL_UID="$(id -u)" docker compose --env-file "${ENV_FILE:-.env}" -f compose.yaml -f deploy/compose.dev.yaml --profile core'

# Compatibility names; use dev and backend-check in new documentation.
alias run-dev := dev
alias backend-lint := backend-check

# Install project dependencies and create local configuration without replacing it.
[group("development")]
setup: backend-install frontend-install bootstrap

# Start the full Docker development stack with hot reload.
[arg("build", long, value="true")]
[group("development")]
dev build="false":
    {{ dev_compose }} up {{ if build == "true" { "--build" } else { "" } }} --watch

# Run after `just dev` starts, in another terminal. Seeds an empty local database.
[group("development")]
demo:
    {{ dev_compose }} exec api dotnet FanFan.Api.dll demo seed

[group("development")]
bootstrap:
    DOTNET_ENVIRONMENT=Development dotnet run --project backend/FanFan.Api --no-launch-profile -- bootstrap "$PWD"

# Check configuration without changing files or starting services.
[group("development")]
doctor: check-toolchain
    {{ dev_compose }} run --build --rm --no-deps api doctor
    {{ dev_compose }} config --quiet
    docker info --format 'Docker engine available'

[group("development")]
run-infra:
    docker compose up -d db

[group("development")]
stop-infra:
    docker compose stop db

[group("development")]
backend-install:
    cd backend && dotnet tool restore && dotnet restore

[group("development")]
frontend-install:
    cd frontend && pnpm install --frozen-lockfile

[group("development")]
backend-dev:
    {{ dev_compose }} up --build api

[group("development")]
frontend-dev:
    cd frontend && pnpm dev

[group("development")]
setup-hooks:
    prek install --force

[group("checks")]
backend-check:
    cd backend && dotnet csharpier check .
    cd backend && dotnet build -c Release -warnaserror
    cd backend && dotnet format style --no-restore --verify-no-changes
    cd backend && dotnet format analyzers --no-restore --verify-no-changes

# Check frontend formatting, lint and types; change no source files.
[group("checks")]
frontend-check: frontend-lint frontend-typecheck

[group("checks")]
frontend-typecheck:
    cd frontend && pnpm check

[group("checks")]
frontend-lint:
    cd frontend && pnpm lint

# Check shared version declarations without installing project dependencies.
[group("checks")]
check-toolchain:
    python3 scripts/check_toolchain.py

[group("tests")]
test-dependencies:
    python3 -m unittest discover -s scripts -p 'test_*.py'

[group("checks")]
renovate-check:
    #!/usr/bin/env bash
    set -euo pipefail
    renovate_version="$(python3 -c 'import tomllib; print(tomllib.load(open(".github/renovate/mise.toml", "rb"))["tools"]["npm:renovate"])')"
    renovate_node="$(python3 -c 'import tomllib; print(tomllib.load(open(".github/renovate/mise.toml", "rb"))["tools"]["node"])')"
    npm exec --yes --package="node@$renovate_node" -- npm exec --yes --package="renovate@$renovate_version" -- bash .github/renovate/check.sh

[group("checks")]
root-lint: check-toolchain docs-links root-prettier

# Check local Markdown links and headings, including the project-owned skills.
[group("checks")]
docs-links:
    lychee --offline --include-fragments=anchor-only --no-progress --hidden \
        '*.md' 'docs/**/*.md' 'backend/*.md' 'frontend/e2e/*.md' '.github/**/*.md' \
        '.agents/*.md' '.agents/context/*.md' '.agents/skills/fanfan-*/*.md'

[group("checks")]
root-prettier:
    frontend/node_modules/.bin/prettier --check "**/*.{md,yml,yaml}" "!frontend/**"

[group("checks")]
dockerfile-lint:
    hadolint backend/Dockerfile frontend/Dockerfile

[group("checks")]
frontend-deadcode:
    cd frontend && pnpm deadcode

[group("formatting")]
backend-format:
    cd backend && dotnet csharpier format .

[group("format")]
frontend-format:
    cd frontend && pnpm format

[group("formatting")]
root-format:
    frontend/node_modules/.bin/prettier --write "**/*.{md,yml,yaml}" "!frontend/**"

[group("tests")]
backend-test:
    cd backend && dotnet test --solution FanFan.slnx -c Release

# Collect backend Cobertura coverage with PostgreSQL in Docker.
[group("tests")]
backend-coverage:
    cd backend && dotnet test --solution FanFan.slnx -c Release --coverage --coverage-output-format cobertura --results-directory TestResults

[group("tests")]
backend-check-migrations:
    cd backend && dotnet ef migrations has-pending-model-changes --project FanFan.Api

[group("tests")]
frontend-test:
    cd frontend && pnpm test

[group("tests")]
frontend-test-cov:
    cd frontend && pnpm test:coverage

# Run Playwright against a production build with a mocked backend.
[group("tests")]
frontend-e2e:
    cd frontend && pnpm e2e

[group("tests")]
frontend-e2e-ui:
    cd frontend && pnpm e2e:ui

[group("tests")]
frontend-e2e-webkit:
    cd frontend && pnpm e2e --project=mobile-webkit

[group("tests")]
frontend-e2e-install-webkit:
    cd frontend && pnpm exec playwright install --with-deps webkit

[group("generation")]
backend-generate-openapi:
    cd backend && DOTNET_ENVIRONMENT=Development Database__Password=export-only dotnet run --project FanFan.Api --no-launch-profile -- export-openapi ../../shared/openapi/openapi.json

[group("generation")]
frontend-generate-api: backend-generate-openapi
    cd frontend && pnpm generate-api

# Regenerate the API client and fail on changed or untracked output.
[group("generation")]
frontend-check-api:
    cd frontend && pnpm generate-api:check

[group("generation")]
backend-generate migration_name:
    cd backend && dotnet ef migrations add {{ quote(migration_name) }} --project FanFan.Api --output-dir Data/Migrations

[group("generation")]
readme-gallery:
    cd frontend && pnpm exec playwright test -c playwright.gallery.config.ts

[group("operations")]
backend-sync target:
    {{ dev_compose }} exec api dotnet FanFan.Api.dll sync {{ quote(target) }}

[group("operations")]
frontend-build:
    cd frontend && pnpm build

# Build and run production images locally, including backups.
[arg("no_build", long="no-build", value="true")]
[group("operations")]
run-prod no_build="false": _backups-dir
    APP_VERSION="$(dotnet msbuild backend/FanFan.Api -getProperty:Version)" docker compose -f compose.yaml --profile core --profile ops up {{ if no_build == "true" { "--no-build" } else { "--build" } }}

# Pull published images and restart the deployed stack.
[group("operations")]
deploy: _backups-dir
    docker compose -f compose.yaml -f deploy/compose.prod.yaml --profile core --profile ops config --quiet
    docker network inspect proxy >/dev/null
    docker compose -f compose.yaml -f deploy/compose.prod.yaml --profile core --profile ops pull
    docker compose -f compose.yaml -f deploy/compose.prod.yaml --profile core --profile ops run --rm --no-deps -T api doctor --production
    docker compose -f compose.yaml -f deploy/compose.prod.yaml --profile core --profile ops up -d --wait --wait-timeout 300 --remove-orphans
    curl --fail --retry 30 --retry-all-errors --retry-delay 2 "http://$(docker compose port api 8080)/debug/health"

_backups-dir:
    mkdir -p backups
    chmod 700 backups
