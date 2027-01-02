# Agent tooling

How the agent setup in this repo works. `AGENTS.md` holds the rules; this file holds the mechanics. Read it when you change the tooling itself.

## Vue skills

[Vue.js AI](https://github.com/vuejs-ai/skills) and [VueUse](https://github.com/vueuse/skills) are pinned with the other project skills. Keep their [Vue](../skills/LICENSE-vuejs-ai-skills) and [VueUse](../skills/LICENSE-vueuse-skills) licenses alongside the skill folders.

Follow the [Vue decision](../../docs/adr/0072-vue-client.md) for stack choices. The [Pinia example](https://skills.sh/vuejs-ai/skills/vue-pinia-best-practices/security/snyk) exposes a token in store state. Fanapp keeps credentials in HttpOnly cookies. The [VueUse catalog](https://skills.sh/vueuse/skills/vueuse-functions/security/snyk) includes WebMCP registration. Leave agent-callable browser tools out of the app.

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
