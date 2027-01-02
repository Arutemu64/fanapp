# Styling and component defaults

[Frontend guide](../frontend.md) · [All tasks](../README.md)

## 3. Styling & Custom UI Rules

- **Tailwind CSS v4**: Theme styling is configured directly in `frontend/src/app.css`. Avoid adding Tailwind v3 style configurations or tailwind.config files.
- Reuse shared styles and [components](components.md). Use Reka UI for interactive primitives.
- Import icons from `@lucide/vue` and brand marks from `~icons/simple-icons/*`. Hide decorative icons from assistive technology.

### Typography Scale

Two fonts are defined in `app.css`: `font-sans` (Onest, body and interface text) and `font-display` (Unbounded: the `text-headline` / `text-section` roles, which pick it up from a base-layer rule, plus hero headings and countdown numerics). Apply sizes by role. `text-headline`, `text-section` and `text-body` are named roles in `app.css` `@theme`, each carrying its size, line height and (for headings) weight, so the scale is retuned there rather than at call sites; a `font-*` or `leading-*` class still overrides the default. Sizes never step down on phones (no `text-sm sm:text-base`):

| Role                 | Classes                                                                 | Notes                                                                                                                                                                                                                                                                                                                                   |
| -------------------- | ----------------------------------------------------------------------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Hero heading         | `font-display text-2xl sm:text-3xl lg:text-4xl font-bold leading-tight` | `font-display` here only                                                                                                                                                                                                                                                                                                                |
| Page heading         | `text-headline`, `text-section`                                         | Use `headerTitle` or the tool registry for static titles. For dynamic titles, set `headerTitle: 'dynamic'` and call `useHeaderTitle` (pass a second getter when the document title differs from the navbar heading). `App.vue` updates `document.title` centrally. Reserve `titlePlacement: 'content'` for login and standalone errors. |
| Card/section heading | `text-section`                                                          | h2 inside cards and page sections, 18px at every width. One step under the page heading (24→18px) and above body (16px), so hierarchy holds on phones, where a 16px heading over 16px body would not read as a heading. Between Material 3's Title Large (22sp) and Title Medium (16sp); iOS Headline is 17pt                           |
| Body paragraph       | `text-body leading-relaxed`                                             | 16px at every width: the default for descriptive text, list-row titles, notification and feedback text. Material 3 Body Large is 16sp and iOS Body is 17pt; nothing shrinks it on phones, the device people read on here                                                                                                                |
| Secondary/helper     | `text-sm leading-snug`                                                  | Helper, hint and error lines next to controls — the size `FieldDescription` / `FieldError` use                                                                                                                                                                                                                                          |
| Label/metadata       | `text-xs leading-none font-medium`                                      | Single-line only — timestamps, badges, tags                                                                                                                                                                                                                                                                                             |
| Primary navigation   | `text-nav-label` (12px)                                                 | Tabs share space according to label width. Labels wrap when larger text needs more room.                                                                                                                                                                                                                                                |
| Count badge          | `text-3xs` (10px)                                                       | Project tokens in `app.css` `@theme`, for the bell's count badge                                                                                                                                                                                                                                                                        |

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

- Keep shared corners in the component or shared class.
- In custom markup, never use `rounded-sm`, `rounded-md`, or bare `rounded` — they have no role in this scale.
- `rounded-2xl` on the outermost container, `rounded-lg` on inner borders/rows inside it.

### Component defaults

Use `.panel` for cards and `.action`, `.secondary` and `.quiet` for actions. Group labelled fields with `.form-stack`. Use `.field` for inputs and `.hint` for supporting text. Change the common styles once in `app.css`.

### Z-Index Scale

Keep page-local sticky controls below the header and navigation (`z-(--z-chrome)`). Portal dialogs to the body with `z-(--z-overlay)` so they cover both.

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
- Use Reka UI dialogs for focus trapping and return focus to the trigger when they close.
