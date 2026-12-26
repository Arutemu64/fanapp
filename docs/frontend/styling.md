# Styling and component defaults

[Frontend guide](../frontend.md) · [All tasks](../README.md)

## 3. Styling & Custom UI Rules

- **Tailwind CSS v4**: Theme styling is configured directly in `frontend/src/app.css`. Avoid adding Tailwind v3 style configurations or tailwind.config files.
- **Component Preference**: Always prioritize the vendored shadcn-svelte components in `#lib/components/ui/` over writing custom elements. They live in the repo as source, so add a missing one with the CLI (`pnpm dlx shadcn-svelte@latest add <name>`) rather than hand-rolling — load the `shadcn-svelte` skill first. Compose them (`Card` + `Field` + `Input`), reach for built-in variants (`variant="outline"`, `size="sm"`) before custom classes, and use semantic tokens for colour. Forms use `Field.FieldGroup` + `Field.Field` (label, control, `Field.FieldError`/`Field.FieldDescription`) — never a raw `div` + `Label` + `<p>`.
- **Icons**: Use `@lucide/svelte` (shadcn's configured `iconLibrary`, set in `components.json`) as the single UI icon set, imported one icon per path (`@lucide/svelte/icons/<name>`; ESLint bans the barrel, which costs every test that reaches it a transform of all icons) — don't add a second general-purpose icon pack (Heroicons, Tabler, etc.); pick the closest Lucide glyph instead. The one exception is brand logos (Telegram, TikTok, VK, and framework marks), which come from `@iconify-json/simple-icons` via `~icons/simple-icons/*` — those official marks have no Lucide equivalent. An icon inside a `<Button>` carries `data-icon="inline-start"` / `inline-end` (the button owns its size and spacing via CSS) — never a manual `size-*` or `me-*`/`mr-*`; the same applies to a `Spinner` swapped in for a loading state. Add icons only when they improve navigation or scanning.

### Typography Scale

Two fonts are defined in `app.css`: `font-sans` (Onest, body and interface text) and `font-display` (Unbounded: the `text-headline` / `text-section` roles, which pick it up from a base-layer rule, plus hero headings and countdown numerics). Apply sizes by role. `text-headline`, `text-section` and `text-body` are named roles in `app.css` `@theme`, each carrying its size, line height and (for headings) weight, so the scale is retuned there rather than at call sites; a `font-*` or `leading-*` class still overrides the default. A new role must also join the tailwind-merge list in `$lib/utils.ts`, or `cn()` reads it as a text colour and drops it — `utils.test.ts` fails if one is missing. Sizes never step down on phones (no `text-sm sm:text-base`):

| Role                 | Classes                                                                 | Notes                                                                                                                                                                                                                                                                                                         |
| -------------------- | ----------------------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Hero heading         | `font-display text-2xl sm:text-3xl lg:text-4xl font-bold leading-tight` | `font-display` here only                                                                                                                                                                                                                                                                                      |
| Page heading         | `text-headline`                                                         | Page titles use 24px type at every width and wrap in full. Tab titles appear in the navbar. Pages with a back action show their title in the scrolling content.                                                                                                                                               |
| Card/section heading | `text-section`                                                          | h2 inside cards and page sections, 18px at every width. One step under the page heading (24→18px) and above body (16px), so hierarchy holds on phones, where a 16px heading over 16px body would not read as a heading. Between Material 3's Title Large (22sp) and Title Medium (16sp); iOS Headline is 17pt |
| Body paragraph       | `text-body leading-relaxed`                                             | 16px at every width: the default for descriptive text, list-row titles, notification and feedback text. Material 3 Body Large is 16sp and iOS Body is 17pt; nothing shrinks it on phones, the device people read on here                                                                                      |
| Secondary/helper     | `text-sm leading-snug`                                                  | Helper, hint and error lines next to controls — the size `FieldDescription` / `FieldError` use                                                                                                                                                                                                                |
| Label/metadata       | `text-xs leading-none font-medium`                                      | Single-line only — timestamps, badges, tags                                                                                                                                                                                                                                                                   |
| Primary navigation   | `text-nav-label` (12px)                                                 | Tabs share space according to label width. Labels wrap when larger text needs more room.                                                                                                                                                                                                                      |
| Count badge          | `text-3xs` (10px)                                                       | Project tokens in `app.css` `@theme`, for the bell's count badge                                                                                                                                                                                                                                              |

**Rules:**

- `text-sm` (14px) is the minimum for any multi-line paragraph.
- `text-xs` is for labels, timestamps, and single-line chips — never for multi-sentence body text.
- No arbitrary font sizes in markup (`text-[10px]`, `text-[0.6rem]`). A size the scale lacks becomes a named `--text-*` token in `app.css` `@theme`, with a comment saying why it exists — Tailwind's own advice is to build "the bulk" from tokens and break out only "once in a while" ([Adding custom styles](https://tailwindcss.com/docs/adding-custom-styles)); a token keeps those exceptions in one searchable place ([Theme variables](https://tailwindcss.com/docs/theme)).
- Always add `sm:` responsive upgrade on headings.
- Body text: `leading-relaxed`. Headings: `leading-tight`.
- Countdown/timer numerics (the `font-display` case): add `tabular-nums` so digit-width stays fixed and the layout never jitters as numbers tick.

### Border-Radius Scale

Three tiers — pick by element role:

| Tier      | Class          | Use for                                                                                                                                                                   |
| --------- | -------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Outer     | `rounded-2xl`  | Every card (the centralized Card default), modals, sheet containers (`MenuGroup`, `HeroCard`, error card, etc.)                                                           |
| Inner     | `rounded-xl`   | Content boxes nested in a page or list rows (voting, notifications, schedule-changes feed), icon containers, social/chip buttons, dropdown popovers, pill-shaped elements |
| Sub-group | `rounded-lg`   | Sections/rows inside a card, toasts, small interactive elements (icon buttons)                                                                                            |
| Circular  | `rounded-full` | Avatars, dot indicators, step-number badges                                                                                                                               |

**Rules:**

- These tiers govern **your own** layout and custom markup. The vendored `ui/` components carry their own radii (e.g. `button.svelte`'s pill with its pressed square-off) — leave those alone; don't override a component to force it onto a tier.
- In custom markup, never use `rounded-sm`, `rounded-md`, or bare `rounded` — they have no role in this scale.
- `rounded-2xl` on the outermost container, `rounded-lg` on inner borders/rows inside it.

### Component defaults live in the component source (don't re-specify them)

shadcn-svelte components are **vendored into the repo as source** under `#lib/components/ui/` — there is no `ThemeProvider` and no central theme object. Each component owns its base classes, usually through a `tv()` (`tailwind-variants`) block at the top of its file (see `button.svelte`, `badge.svelte`). Colour, radius and spacing come from the CSS variables in `src/app.css`, and `cn()` (clsx + `tailwind-merge`) lets a call site's `class` override any base class it needs to — the consumer's `class` is merged _after_ the base, so it wins.

**Standing rule:** change an app-wide default in **one** place — the component's own source (its `tv()` base) or the shared token in `app.css` — never by repeating the same override on every instance. `class` on an instance is for _layout_ (width, margin, grid placement) and genuine one-off deviations, not for re-setting a colour or radius the component already carries.

Where the app-wide knobs live:

| Knob                         | Source of truth                                                                                                                                                                                                                                                                                                  |
| ---------------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Radius scale                 | `--radius` in `src/app.css` (`--radius-sm/md/lg/xl` derive from it); components read it as `rounded-md`/`rounded-lg`/`rounded-xl`                                                                                                                                                                                |
| Semantic colours             | the `--background`/`--foreground`/`--card`/`--muted`/`--primary`/… tokens in `src/app.css` (`:root` + `.dark`), exposed as `bg-*`/`text-*` utilities. `--primary` is wired to the forest-green primary and is mode-aware, so `bg-primary`/`text-primary` are on-brand with **no** `dark:` needed (see Dark Mode) |
| Brand palette                | the `--color-primary-*` / `--color-secondary-*` forest-green and blossom-pink scales in `@theme`, used directly as `bg-primary-600` / `text-primary-400`; the semantic `--primary` points into this scale (`600` light, `400` dark)                                                                              |
| A component's own base style | the `tv()` block at the top of that component's `.svelte` file in `ui/`                                                                                                                                                                                                                                          |

So:

- A plain instance of a `ui/` component is already correct — **do not** re-add a class it already carries (`rounded-xl` on a `<Button>` is redundant; the button sets its own radius).
- Reach for a **variant** before a class: `variant="outline"`/`"secondary"`/`"destructive"`, `size="sm"`/`"icon"`. Add `class` only for layout or a genuine one-off (`rounded-2xl` on a large feature card, `class="w-full"` on a stacked CTA); it wins via `cn()`/`tailwind-merge`.
- **`Button` sizes meet the 44px touch target in the base**, one rung above the upstream shadcn defaults (see the comment in `button.svelte`): `default`/`icon` are 44px, `sm`/`icon-sm` 40px, `lg`/`icon-lg` 48px — this is a phone-first app, so a plain `<Button>` is already tappable and needs **no** `min-h-11`. `xs`/`icon-xs` stay 24px (WCAG 2.2 AA min) as a deliberate opt-in for dense desktop-only chrome — never a mobile tap target. Existing `class="min-h-11"` on instances is redundant on a `default` button (harmless) and only still forces the extra 4px on an `sm` one; don't add it to new buttons.
- Need a different app-wide default (say every `Card` flatter)? Edit `card.svelte` once, or the relevant token in `app.css` — one edit, not a sweep across every call site.

### Syncing `ui/` with upstream shadcn-svelte

We own these files, so upstream fixes don't arrive on their own, and `shadcn-svelte update` **overwrites** them: it doesn't merge. A sync is a diff that you read and merge by hand. The process follows the "diff against upstream, then reapply" workflow from [Vercel Academy](https://vercel.com/academy/shadcn-ui/updating-and-maintaining-components) and [21st.dev](https://21st.dev/blog/keeping-copied-components-updated). We don't keep a pristine upstream copy in the repo; the tags below take its place.

**Tag every deviation.** Any edit that makes a `ui/` file differ from what the registry ships gets a comment that starts with `Deviates from upstream:` and says why (a project variant, a 44px tap target, a Russian label, a lint workaround). The tag is how the next sync tells our intent from a stale upstream line, so `grep -rn "Deviates from upstream" frontend/src/lib/components/ui` lists everything to keep. Systemic differences need no tag: the `#lib` alias, Prettier and ESLint import order.

**When to sync.** Sync when one of these happens, not on a schedule:

- bits-ui or Tailwind gets a major bump
- a bug upstream may already have fixed
- an occasional review of the behaviour-heavy components (Dialog, Select)

**How:**

1. Start from a clean tree. Run `pnpm dlx shadcn-svelte@latest update --all --yes --no-deps-install` in `frontend/`, then save `git diff frontend/package.json` and revert the file with `git checkout`. The CLI bumps every dependency it touches to the newest version, which usually falls inside the pnpm `minimumReleaseAge` window (`pnpm-workspace.yaml`), and it can add packages we have rejected (`cn`, `mode-watcher`). Renovate owns routine bumps.
2. Strip formatting noise so only real changes remain: `pnpm exec eslint --fix src/lib/components/ui src/lib/utils.ts`, then `pnpm exec prettier --write` on the same paths.
3. Read `git diff` file by file:
   - A hunk that removes a `Deviates from upstream:` tag, or the code under one, is upstream overwriting us. Restore it with `git checkout -- <file>`, then hand-port any real upstream change from that file.
   - Other hunks are candidate upstream changes. Check them against the [shadcn-svelte repo](https://github.com/huntabyte/shadcn-svelte): the component in `docs/src/lib/registry/ui/` and its `cn-*` style classes in `docs/src/lib/registry/styles/style-vega.css`. Use `git log -S "<class>"` there to see when and why a line changed.
4. Don't trust the CLI's style flattening blindly. In 1.7.0 it baked a context-only rule (`.cn-card-content:has(> …)`, `flex flex-col gap-3`) into every `Card.Content`, left `cn-input-otp` unresolved (losing `gap-2`), dropped `cn-select-content-logical`, and swapped `cn()` in `utils.ts` for a new `cn` npm package. Compare against `style-vega.css` whenever a class appears or disappears.
5. A new upstream file (e.g. `select-value.svelte`) can be taken as is. A new deviation you add while merging gets its tag.
6. Check whether a merged change actually needs a newer dependency. The registry pins no versions, so the CLI's bump from step 1 says nothing either way. Look for:
   - a new prop, snippet or export from `bits-ui` (`svelte-check` catches these as type errors)
   - a new Lucide icon import
   - a Tailwind variant such as `data-checked:` that comes from `shadcn-svelte/tailwind.css`, imported in `app.css`. Diff its `@custom-variant` list against upstream `packages/cli/src/tailwind.css`, because an undefined variant fails silently with no style and no error.

   For the floor upstream builds against, see the dependency ranges in its `docs/package.json`. If a change does need a bump, make it in the same PR: `pnpm up <pkg>@<version>` with the oldest version that has what you need, clear of the release-age window, and update every pinned site per [docs/dependencies.md](../dependencies.md). If no such version has cleared the window yet, hold that hunk back with a TODO rather than adding a `minimumReleaseAgeExclude` entry.

7. Run `just frontend-check` and `just frontend-test`, and let CI run E2E. If the change is visible, look at the affected screens.

### Z-Index Scale

The cross-component ladder is defined once as CSS variables in `app.css`
(`@theme`) and referenced with the Tailwind v4 shorthand `z-(--z-overlay)`.
Tailwind v4 has no named `z-*` utilities, so CSS variables are the idiomatic
single source of truth — **never invent ad-hoc `z-*` values or hardcode a rung
number in a component.**

| Layer          | Token / class          | Elements                                                                                                                                                                                           |
| -------------- | ---------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Base content   | `z-0` / auto           | In-flow page content                                                                                                                                                                               |
| In-page sticky | `z-10` – `z-30`        | Page-local sticky headers and FABs that must stay _below_ chrome (schedule day-tab bar, sub-headers, "now on stage" bar; overlay-internal controls). Local stacking, **not** tokenized.            |
| Top chrome     | `z-(--z-chrome)` = 40  | The hide-on-scroll top chrome overlay in `(app)/+layout.svelte` — the `AppNavbar` and connection banner. The layout owns its positioning (a sticky wrapper it slides with `top`), not `AppNavbar`. |
| Overlays       | `z-(--z-overlay)` = 50 | Mobile bottom nav, toasts, update prompt, skip link, and the portaled shadcn overlays (`Dialog`, `Sheet`), portaled to `body`                                                                      |

**Rules:**

- Top chrome stays _below_ overlays (`--z-chrome` < `--z-overlay`) so drawers/modals cover it.
- In-page sticky content stays _below_ the navbar (`≤ z-30` < 40) — it scrolls under the chrome, never over it. This band is page-local and intentionally left on plain utilities, not tokens.
- **`--z-overlay` is pinned to `50` to match the vendored shadcn overlays.** `Dialog` and `Sheet` (bits-ui) hardcode `z-50` on their content and backdrop and never read the token, so the two must stay numerically equal — change one, change the other, or the portaled surfaces drift off the ladder.
- **Inline vs portaled overlays.** The shadcn `Dialog` and `Sheet` portal to `body` (via bits-ui, after the bottom nav in the DOM) and carry their own `z-50`, so `--z-overlay` already covers the nav via paint order — don't override it. An overlay rendered **inline** sits at its source position _before_ the bottom nav, so it would need a rung above `--z-overlay` to win — prefer portaling instead.

The boot splash (`#app-splash`, `z-index: 9999` in `app.html`) sits off this ladder on purpose: it is plain pre-bundle CSS with no access to the token layer, and must cover everything until the root layout mounts and removes it.

### Dark Mode

The `dark:` variant in `app.css` follows the `.dark` class on `<html>`. The HTML shell and theme service keep that class, `color-scheme`, and `theme-color` in sync. Selecting Авто clears the saved override. The `storage` event applies preference changes in other tabs.

- **Neutrals ride the semantic tokens.** Surfaces and text use `bg-background`/`bg-card`/`bg-muted`, `text-foreground`/`text-muted-foreground`, `border-border` — one token is already correct in both modes, so they take **no** `dark:` override. Don't reach for raw `gray-*` + a `dark:gray-*` pair; that's the pattern the shadcn migration removed.
- **The semantic `--primary` is brand-wired and mode-aware** — forest-green `--color-primary-600` in light, the lighter `-400` in dark (so `text-primary` clears AA on the dark surface; `--primary-foreground` flips white→dark to stay AA on the fill). Because it switches by mode itself, `bg-primary`/`text-primary` take **no** `dark:` override.
- **Raw brand-scale and status colours stay explicit.** A fixed brand-scale utility used directly (`bg-primary-600`, `text-primary-400`) or a status hue (green/amber/red/blue) is one shade, so it _does_ ship a `dark:` variant for every surface — never light-only. Never raw hex.
- "Active/selected" = ring/border + badge, not a bold fill (don't signal by color alone; keep dark text contrast). Cards: `ring-2 ring-green-600 dark:ring-green-500` (ring only, no fill either mode — keeps neutral card + readable green badge; ring shade tuned per mode for 3:1 non-text contrast). Rows: left accent bar (`border-l-4 border-transparent` everywhere, `border-green-500` active — reserves space, no shift) + `bg-green-100 dark:bg-green-900/40`.

The Spring 2027 palette pairs forest-green actions and headings with pale leaf surfaces. Blossom pink marks secondary accents. Keep the light page white. On desktop, the sticky header shows its divider once content scrolls beneath it. The home photo fills the rounded card edge to edge. Its dark overlay carries white text over the original key art. Check small text over the brightest crop at phone and desktop widths. [WCAG text contrast](https://www.w3.org/WAI/WCAG22/Understanding/contrast-minimum.html)

Use the [WCAG contrast guidance](../../.agents/skills/antislop-human/references/WCAG.md) and the [dark-mode guide](../../.agents/skills/modern-web-guidance/guides/visual-design/dark-mode.md).

### Accessibility

- **Text contrast:** normal text needs `4.5:1`. Only large text (`24px+` regular, or about `18.66px+` bold — WCAG's `18pt` / `14pt` bold) qualifies for `3:1` ([WCAG 1.4.3](https://www.w3.org/WAI/WCAG22/Understanding/contrast-minimum.html)). Upstream `antislop` R-25 and `antislop-human` list `18px+`; follow WCAG 1.4.3 here.
- **Dialog focus trapping:** use the vendored shadcn-svelte `Dialog` / `Sheet` primitives (bits-ui) rather than the static fallback trap in `antislop-human/references/A11Y-PATTERNS.md`, which snapshots tab stops once, includes disabled/hidden controls, and skips keyboard handlers when empty. Add keyboard regression checks for dynamic, disabled, or empty dialogs when changing dialog behavior.
