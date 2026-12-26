# Agent tooling

How the agent setup in this repo works. `AGENTS.md` holds the rules; this file holds the mechanics. Read it when you change the tooling itself.

## Svelte AI tooling

Codex loads the Svelte MCP server from [`.codex/config.toml`](../../.codex/config.toml) in a trusted checkout. Renovate updates the Svelte MCP pin in `.mcp.json`, `.codex/config.toml` and `.vscode/mcp.json` together. Run `just check-toolchain` after manual changes. The Svelte skills are shared under `.agents/skills/`. [Svelte AI tooling](https://svelte.dev/docs/ai/overview)

The Codex server uses the environment's HTTP proxy settings to fetch Svelte documentation. [Node.js proxy settings](https://nodejs.org/learn/http/enterprise-network-configuration)

The `@sveltejs/mcp` 0.1.x CLI accepts only a major for `--svelte-version` (`5`).

## Svelte runtime diagnostics

Use Svelte DevTools to trace reactivity or compare render profiles. Install the locked frontend dependencies with `just frontend-install` and start the frontend with `SVELTE_DEVTOOLS=1 just frontend-dev`. Open the app and reproduce the interaction in a browser. For the standalone panel, open `/.svelte-devtools/` on the same origin and enter the pairing code from the frontend terminal. [Svelte DevTools setup](https://github.com/sveltejs/vite-devtools-svelte#setup)

If the first panel shows an authorization error after pairing, click **Retry**. [Upstream pairing issue](https://github.com/sveltejs/vite-devtools-svelte/issues/262)

For a host dev server, the project Codex config starts `svelte-devtools` with the installed frontend package. Open a new Codex session in the trusted checkout and use `list_dev_servers` to find fanapp. For Docker, start with `SVELTE_DEVTOOLS=1 just dev --build` after installing the dependency. Register the relay inside the frontend container so it can discover the server and read its rotating token. Run this from the checkout root and open a new Codex session there.

```sh
codex mcp add svelte-devtools-docker -- env LOCAL_UID="$(id -u)" docker compose \
  -f compose.yaml -f deploy/compose.dev.yaml --profile core \
  exec -T frontend pnpm exec vite-devtools-svelte mcp
```

Use local demo data. Record the same action with the same data before and after a change, then compare the sessions. Start with render counts and hotspots, inspect individual reactive scopes as needed, and check capture coverage before drawing conclusions. Keep captures in memory unless you need to preserve them. [MCP tool reference](https://sveltejs.github.io/vite-devtools-svelte/mcp/)

## Vendored skills

Update vendored skills with `npx skills update --project`. `skills-lock.json` records their sources. The `fanfan-*` skills are local to Fanapp. After an update:

- Inspect `git diff skills-lock.json` and changed files for new executable scripts, nested duplicate skills, license changes, and untracked files.
- Confirm local `fanfan-*` skills were not overwritten.
- Run `npx skills check -p` to verify zero drift from `skills-lock.json`.

Codex discovers skills from their names and descriptions in `.agents/skills/`. Keep those descriptions specific to the tasks that need them. Put project rules and guide links in `AGENTS.md`. Keep examples and longer workflows in the guide or skill that owns them. [Codex skill guidance](https://learn.chatgpt.com/docs/build-skills)

Matt Pocock's engineering and productivity skills are installed in the shared `.agents/skills/` directory. Fanapp disables `mattpocock-skills@mattpocock` in [`.codex/config.toml`](../../.codex/config.toml); verify skill discovery in a fresh trusted session if plugin-qualified copies still appear. [Upstream bundle](https://github.com/mattpocock/skills) · [MIT license](../skills/LICENSE-mattpocock-skills)

[Modern Web Guidance](https://github.com/GoogleChrome/modern-web-guidance) is installed at `.agents/skills/modern-web-guidance/`. A copy of its upstream [Apache 2.0 license](../skills/LICENSE-modern-web-guidance) sits alongside the other vendored licenses so the skill folder stays pure upstream. Its guides use [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) and include material derived from MDN and W3C, WHATWG, and IETF specifications. Its skill instructions run `npx -y modern-web-guidance@latest`, which updates independently of `skills-lock.json`. [Upstream license notice](https://github.com/GoogleChrome/modern-web-guidance#license)

Vendored skills stay pure upstream with no local patches. Run `npx skills install --force --frozen-lockfile` to restore any folder that drifts from `skills-lock.json`. Project-specific corrections live in the owning Fanapp guide (for example, WCAG contrast and dialog rules in [styling.md](../../docs/frontend/styling.md#accessibility)).

## Test audits

Use Fanapp's test commands and CI workflow when applying the `test-audit` skill in this checkout. [Testing guide](../../docs/testing.md) · [CI workflow](../../.github/workflows/ci.yml)

The skill's writing guide and proof policy live outside the installed folder. Read them at the pinned upstream commit (`6a8dff44`). [Writing tests](https://github.com/openclaw/openclaw/blob/6a8dff446563455399e0387731c07965b34f5b61/docs/help/testing/writing-tests.md) · [Proof policy](https://github.com/openclaw/openclaw/blob/6a8dff446563455399e0387731c07965b34f5b61/.agents/skills/openclaw-testing/SKILL.md#proof-policy) · [MIT license](../skills/LICENSE-openclaw)

## CodeGraph

CodeGraph is opt-in. Check that the local index and tools are available before using it. The tracked `.codegraph/.gitignore` reserves the directory for local index files.
