set default-list

dev_compose := 'docker compose --env-file "${ENV_FILE:-.env}" -f compose.yaml -f deploy/compose.dev.yaml --profile core'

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
    {{ dev_compose }} exec api cli demo seed

[group("development")]
bootstrap:
    cd backend && uv run --locked python scripts/bootstrap.py

# Check configuration without changing files or starting services.
[group("development")]
doctor: check-toolchain
    uv run --project backend --locked python -m fanfan.main.doctor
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
    cd backend && uv sync --all-groups --locked

[group("development")]
frontend-install:
    cd frontend && pnpm install --frozen-lockfile

[group("development")]
backend-dev:
    cd backend && uv run --locked python -m fanfan.main.web

[group("development")]
backend-worker:
    cd backend && uv run --locked worker

[group("development")]
frontend-dev:
    cd frontend && pnpm dev

[group("development")]
setup-hooks:
    cd backend && uv run --locked prek install --force

# Check backend formatting, lint, types and import boundaries; change no source files.
[group("checks")]
backend-check: _backend-lint backend-typecheck backend-import-lint

# Check frontend formatting, lint and types; change no source files.
[group("checks")]
frontend-check: frontend-lint frontend-typecheck

[group("checks")]
backend-typecheck:
    cd backend && uv run --locked ty check

[group("checks")]
frontend-typecheck:
    cd frontend && pnpm check

[group("checks")]
frontend-lint:
    cd frontend && pnpm lint

[group("checks")]
backend-import-lint:
    cd backend && uv run --locked lint-imports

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
    npm exec --yes --package="node@$renovate_node" -- npm exec --yes --package="renovate@$renovate_version" -- renovate-config-validator --strict --no-global .github/renovate.jsonc

[group("checks")]
root-lint: check-toolchain root-prettier

[group("checks")]
root-prettier:
    frontend/node_modules/.bin/prettier --check "**/*.{md,yml,yaml}" "!frontend/**"

[group("checks")]
dockerfile-lint:
    hadolint backend/Dockerfile frontend/Dockerfile

[group("checks")]
backend-deadcode:
    cd backend && uv run --locked vulture

[group("checks")]
frontend-deadcode:
    cd frontend && pnpm deadcode

[group("formatting")]
backend-format:
    cd backend && uv run --locked ruff format src/fanfan tests scripts --respect-gitignore

# Sort dependencies, apply Ruff fixes, then format Python.
[group("formatting")]
backend-fix: backend-sort-deps && backend-format
    cd backend && uv run --locked ruff check src/fanfan tests scripts --respect-gitignore --fix

[group("formatting")]
backend-sort-deps:
    cd backend && uv run --locked uv-sort

[group("formatting")]
frontend-format:
    cd frontend && pnpm format

[group("formatting")]
root-format:
    frontend/node_modules/.bin/prettier --write "**/*.{md,yml,yaml}" "!frontend/**"

# Run backend unit tests without Docker.
[group("tests")]
backend-test:
    cd backend && uv run --locked pytest tests -m unit

# Run all backend tests with coverage (requires Docker).
[group("tests")]
backend-test-cov:
    cd backend && uv run --locked pytest tests --cov --cov-report=term-missing

# Run backend integration tests (requires Docker).
[group("tests")]
backend-test-integration:
    cd backend && uv run --locked pytest tests/integration

# Check migration drift and downgrade behavior (requires Docker).
[group("tests")]
backend-check-migrations:
    cd backend && uv run --locked pytest tests/integration/test_migrations.py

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
frontend-generate-api: backend-generate-openapi
    cd frontend && pnpm generate-api

# Regenerate the API client and fail on changed or untracked output.
[group("generation")]
frontend-check-api:
    cd frontend && pnpm generate-api:check

[group("generation")]
backend-generate-openapi:
    cd backend && uv run --locked python -m fanfan.main.generate_openapi

[group("generation")]
backend-generate-vapid:
    cd backend && uv run --locked generate-vapid

# Autogenerate a migration against the configured database; review the result.
[group("generation")]
backend-generate migration_name:
    cd backend && uv run --locked alembic revision --autogenerate -m {{ quote(migration_name) }}

# Autogenerate a migration against a disposable Postgres; review the result.
[group("generation")]
backend-generate-auto migration_name:
    cd backend && uv run --locked python scripts/generate_migration.py {{ quote(migration_name) }}

[group("generation")]
backend-generate-schedule-template:
    cd backend && uv run --locked python scripts/generate_schedule_template.py

[group("generation")]
readme-gallery:
    cd frontend && pnpm exec playwright test -c playwright.gallery.config.ts

# Apply migrations to the configured database.
[group("operations")]
backend-migrate:
    cd backend && uv run --locked alembic upgrade head

# Seed demo data through the host CLI; use demo for the Docker stack.
[group("operations")]
backend-seed-demo:
    cd backend && uv run --locked python -m fanfan.main.cli demo seed

[group("operations")]
backend-sync target:
    cd backend && uv run --locked python -m fanfan.main.cli sync {{ quote(target) }}

[group("operations")]
frontend-build:
    cd frontend && pnpm build

# Build and run production images locally, including backups.
[arg("no_build", long="no-build", value="true")]
[group("operations")]
run-prod no_build="false": _backups-dir
    APP_VERSION="$(cd backend && uv version --short)" docker compose -f compose.yaml --profile core --profile ops up {{ if no_build == "true" { "--no-build" } else { "--build" } }}

# Pull published images and restart the deployed stack.
[group("operations")]
deploy: _backups-dir
    docker compose -f compose.yaml -f deploy/compose.prod.yaml --profile core --profile ops config --quiet
    docker network inspect proxy >/dev/null
    docker compose -f compose.yaml -f deploy/compose.prod.yaml --profile core --profile ops pull
    docker compose -f compose.yaml -f deploy/compose.prod.yaml --profile core --profile ops run --rm --no-deps -T api python -m fanfan.main.doctor --production
    docker compose -f compose.yaml -f deploy/compose.prod.yaml --profile core --profile ops up -d --wait --wait-timeout 300 --remove-orphans

_backups-dir:
    mkdir -p backups
    chmod 700 backups

_backend-lint:
    cd backend && uv run --locked uv-sort --check
    cd backend && uv run --locked ruff check ../scripts
    cd backend && uv run --locked ruff format --check ../scripts
    cd backend && uv run --locked ruff format --check src/fanfan tests scripts --respect-gitignore
    cd backend && uv run --locked ruff check src/fanfan tests scripts --respect-gitignore
