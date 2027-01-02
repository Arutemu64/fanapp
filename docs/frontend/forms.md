# Mobile forms, cleanup and localization

[Frontend guide](../frontend.md) · [All tasks](../README.md)

## 4. Mobile Layout & Forms

- **Mobile-First**: Design for narrow mobile screens first. Keep content inside standard layout containers.
- Let the browser set the root font size. The shell opts into OS text scaling where supported. The verification code uses one input with six cells that fit the available width. Bottom navigation labels wrap within their tabs.
- **Bottom Spacing**: Add bottom padding/spacing to pages to prevent fixed mobile bottom navigation tabs from covering active controls.
- **Glass surfaces**: only the navigation layer is translucent (the top bar and the bottom-nav pill) — content never is, the split Apple draws for Liquid Glass. Each pairs a tint with `backdrop-blur-*` and swaps to an opaque fill under the `reduced-transparency:` variant (`app.css`). An ancestor with `view-transition-name` ([CSS View Transitions §2.1.1](https://drafts.csswg.org/css-view-transitions-1/)), `filter`, `opacity < 1` or a `mask` is a [Backdrop Root](https://drafts.csswg.org/filter-effects-2/#backdrop-root) and silently blurs nothing beneath it — put the blur on the named element itself.
- **Touch & Inputs**: Generic mobile rules (≥44px touch targets, semantic input `type`, `autocomplete`, password show/hide) live in `ui-ux-pro-max` — apply them; not restated here.
- Keep fixed controls inside safe area insets. AppNavigation measures the dock. Use `--bottom-nav-clearance` for scrolling content and floating actions.
- Use the shared `hover:` variant for mouse hover and touch press feedback. Honor reduced motion.

- **Form Submissions**: Disable submit buttons and display inline spinners/loading messages when submissions are in-flight.
- **Feedback Scopes**: Place validation errors inline (directly near the related input field). Reserve toasts for transient action results.
- Render cached content while a request refreshes. Use QueryState for loading, retry and offline states.

## 5. Cleanups & Memory Management

Use VueUse listeners and timers inside setup. Dispose resources with `onScopeDispose`. Stop camera tracks and cancel pending searches before leaving a tool.

## 6. Language & Copy

Russian copy is mandatory for all user-facing text — buttons, placeholders, errors, toasts, empty states (AGENTS.md, "Never"). Keep sentences brief, direct, and actionable; never surface raw backend exceptions or stack traces.

### Messages (Paraglide JS)

Every user-facing string lives in `frontend/messages/ru.json` and is used as a typed function: `import { m } from '#lib/paraglide/messages.js'`, then `m.feedback_sent()` or `m.import_error_cell_empty({ at })` (decision: [ADR-0027](../adr/0027-paraglide-js-for-user-facing-copy.md)). The one exception is the guide's long-form articles — Markdown in `src/content/guide/`, compiled by unplugin-vue-markdown, one file per page and listed on Home automatically ([ADR-0072](../adr/0072-vue-client.md)).

- **Keys** are `snake_case`, grouped by feature prefix (`feedback_`, `voting_`, `tool_`, …). Text shared by several screens takes a `common_` key rather than a copy per screen.
- **Compile output** (`src/lib/paraglide/`) is gitignored. `pnpm install` generates it (`prepare`) and the Vite plugin refreshes it on `dev`/`build`, so lint and `vue-tsc` work before any build. Change the strategy or paths in `vite.config.ts` and `prepare` together.
- **Plurals** use a variant message (`declarations` + `plural` selector with `one`/`few`/`many`); `*` takes the `few` form, which is what fractions need in Russian. Never concatenate a number with a word.
- **Module-level maps** (roles, nav items, error codes) hold the message _function_ (`role_visitor`, not `role_visitor()`) and call it at render time, so the text is resolved when it is shown rather than frozen at import.
- **Not covered:** `index.html` and `public/manifest.json` are static files outside the bundle; keep their copy in step with `app_name` by hand. Backend emails and notifications are Jinja templates.
- Keep links and emphasis inside one message with Paraglide markup. Render message parts with `RichMessage.vue` and a named slot per tag.
