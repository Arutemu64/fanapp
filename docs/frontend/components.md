# Component inventory

[Frontend guide](../frontend.md) · [All tasks](../README.md)

## 8. Component Placement & Reusable Inventory

Pages live in [src/pages](../../frontend/src/pages/). Keep a feature's components, composables and pure logic together. Staff pages live under `src/tools/`. Move shared UI to [src/components](../../frontend/src/components/) and shared logic to `src/lib/`.

- `App.vue` owns the header, Back link, connection banner, route focus and toaster. `AppNavigation` renders the five sections. The Pinia tab store remembers filters and the notification origin for the current account.
- `QueryState`, `StaleDataNotice`, `EmptyState` and `LoadMoreButton` handle reads. Prefer the standard empty and retry states. See [query patterns](../api.md#one-configured-client-one-query-cache).
- `SearchInput` supports clearing and returning focus. Cancel debounced searches when clearing, leaving a tool or navigating Back.
- `RichMessage` renders inline markup from Paraglide. Use [Russian copy](forms.md#6-language--copy) for titles, accessible names and errors.
- `NotificationBody` renders live and cached notification bodies as [DOMPurify](https://github.com/cure53/DOMPurify#control-our-allow-lists-and-block-lists) fragments. Keep its formatting tags in sync with [NotificationHtml](../../backend/FanFan.Api/Features/Notifications/NotificationHtml.cs). Render titles as plain text.
- `BarcodeScanner` supports a camera and image files. Load it asynchronously and release the camera on exit. Test image decoding with the production worker offline.
- `DialogModal`, `DialogContent`, `AlertDialogModal` and `SwitchRow` wrap Reka UI controls. Use the existing [dialog conventions](modals.md).
- [useMinuteClock](../../frontend/src/lib/composables/useMinuteClock.ts) shares one 60-second timer across active consumers for relative timestamps in the festival timezone and disposes it when the last consumer unmounts.

### When to split a large component

Keep one cohesive interaction together. Extract pure formatting or filtering into a tested TypeScript module. Use a composable for a lifecycle or data subscription shared between pages, as in [useProgramme](../../frontend/src/schedule/useProgramme.ts). Keep props and emitted events typed.
