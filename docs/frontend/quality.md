# Accessibility, loading states, linting and venue maps

[Frontend guide](../frontend.md) · [All tasks](../README.md)

## 9. Accessibility

Keep a single page heading, descriptive Russian labels and visible keyboard focus. Test touch targets at phone width, 200% text and both themes. On navigation, retain the shared chrome and focus the main region. Mark the current tab as the page or the enclosing location.

## 10. Loading, Empty & Error States

Use `QueryState` with `useQueryView`. Supply a retry for an initial failure. Keep previously loaded rows visible during refresh and use `StaleDataNotice` for saved data. Give empty results a useful next action.

## 11. Linting, Formatting & Imports

Run `just frontend-check` from the repository root. Warnings fail the check. To investigate a failure, run the matching command from `frontend/`.

- `pnpm lint:oxlint` runs the [fast correctness checks](../../frontend/.oxlintrc.json).
- `pnpm lint:eslint` runs [type-aware rules](../adr/0031-strict-type-aware-linting.md), Vue template and accessibility checks, TanStack Query, Vitest and Playwright rules. Keep this check uncached. [ESLint's file cache](https://typescript-eslint.io/troubleshooting/faqs/eslint/) can miss errors when an imported type changes.
- `pnpm lint:format` checks formatting and Tailwind class order with Prettier. Review [design tokens](styling.md) separately.
- `pnpm check` runs `vue-tsc --build` with strict template checks. The [app](../../frontend/tsconfig.app.json) uses browser types and the [worker](../../frontend/tsconfig.worker.json) uses Web Worker types. The [Node project](../../frontend/tsconfig.node.json) includes DOM types for Playwright callbacks that run in the page.

Follow the [ESLint complexity limits and import rules](../../frontend/eslint.config.js). Use `import type` for types and `#lib/` for shared modules. Keep feature components beside their pages or in their feature folder. If a rule misreads the code, use the reporting tool's directive and explain the exception with `-- reason`. Each linter rejects its own unused directives.

## 12. Update the venue map

Start in [layout.ts](../../frontend/src/lib/data/maps/layout.ts). Find the place by ID from its link, for example `/map?place=merch`. If you only know the Russian name, search [ru.json](../../frontend/messages/ru.json) and look up its message key in the layout. The first plan opens by default. Rows appear in array order.

- **Move a booth.** Change its `spaces`. For example, to swap merch and Autosushi, give merch `['west-booth']` and Autosushi `['east-booth']`. Keep both IDs. To move between plans, move the whole row and choose a space and free number on the destination plan.
- **Renumber or reorder.** Edit `number` to match printed signage. Use a unique positive integer per plan. Moving a row only changes legend order.
- **Close a booth.** Remove its row. Leave the space available for another event. Remove a closed plan from the exported `layout` array.
- **Rename or replace.** Correct spelling in the message file. For a different exhibitor, assign a new unique lowercase slug and a new Russian message key. Never reuse a retired ID.
- **Add a temporary booth.** Copy a row and change its ID, number and message. Use an unused named space or supply a rectangle directly, for example `spaces: [{ x: 300, y: 400, w: 40, h: 30 }]`. Take coordinates from the plan, with x increasing right and y increasing down. Use multiple spaces for one highlight group, as with `photo-zone`. Keep them on the same physical floor.
- **Change the building.** Edit [venue.ts](../../frontend/src/lib/data/maps/venue.ts) for reusable spaces, walls and stairs. On the combined drawing, third-floor spaces carry `floor: m.map_point_on_floor_3`. The label follows the space when occupants move.

For the next event, edit the active layout in place. Git preserves previous revisions. The app bundles the map for offline use, so publish a new frontend build for changes to reach visitors.

From `frontend/`, run `pnpm run prepare` after changing messages, then `pnpm test maps.test.ts mapSelection.test.ts` and `pnpm check`. Check the affected link and search on a phone-sized screen. Verify the highlighted booth against the organizer's plan. Automated checks catch duplicate rectangles and out-of-bounds spaces, but cannot tell whether a booth blocks a doorway. Update event-specific examples in `e2e/map.spec.ts` if the corresponding places change.
