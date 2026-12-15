#!/usr/bin/env bash
set -euo pipefail

renovate-config-validator --strict --no-global .github/renovate.jsonc
node .github/renovate/policy.test.mjs "$(command -v renovate-config-validator)"
