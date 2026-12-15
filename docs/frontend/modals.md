# Dialogs and confirmations

[Frontend guide](../frontend.md) · [All tasks](../README.md)

## 7. Modal Conventions

Informational and form modals use the shadcn `Dialog` (`#lib/components/ui/dialog`). Confirmations use `AlertDialog` (`#lib/components/ui/alert-dialog`). Both are driven by `bind:open`.

The shared `Dialog` caps its height to the dynamic viewport in both layouts. The body scrolls on short screens and the close button stays fixed within the dialog.

**Below `sm` a `Dialog` is a bottom sheet.** `dialog-content.svelte` itself lays it out against the bottom edge, full width, with its body scrolling when it outgrows the screen (the close button stays put); from `sm` up it is the centred dialog. While an on-screen keyboard is open the sheet stays anchored and pads its content above the keyboard, sizing the strip from `window.visualViewport` (`#lib/utils/keyboardInset.ts`): Mobile Safari only shrinks the visual viewport, and the `interactive-widget` viewport key that would resize the page instead is Chrome-only. It closes the usual ways (X, backdrop tap, Escape); there is deliberately no swipe-to-dismiss, nor a drag handle that would promise one, since a hand-rolled JS drag is the part of a sheet most prone to jank and the layout is what carries the native feel. Every `Dialog` gets this for free — write a modal once, as below. `AlertDialog` stays centred on purpose (see "Confirmations"). We don't use shadcn's `Drawer`: it is built on `vaul-svelte`, which is still a `1.0.0-next` pre-release last published in March 2025 and ports a Vaul that its author has marked unmaintained, and it would split every modal into a `Dialog`/`Drawer` pair. `Sheet` (side panel) remains available in the registry if one is ever needed.

### Structure: Root → Content → Header → Title + Description

Every modal is a `Dialog.Root` + `Dialog.Content`, and the title is a real `Dialog.Title` — **required**, because bits-ui wires it to the dialog for screen readers (never a raw `<h3>`; use `class="sr-only"` to hide it visually). Add a `Dialog.Description` too — also **required**: bits-ui wires it as `aria-describedby` and logs a dev warning when it is absent. When a modal has a natural lead sentence, make _that_ the `Dialog.Description`; when the body speaks for itself (a form), add a concise `class="sr-only"` one stating the purpose. Pair the title with a contextual icon and constrain the width on `Content`:

```svelte
<Dialog.Root bind:open>
  <Dialog.Content class="sm:max-w-md">
    <Dialog.Header>
      <Dialog.Title class="flex items-center gap-2">
        <SomeIcon class="size-5 text-muted-foreground" />
        Заголовок
      </Dialog.Title>
      <Dialog.Description class="sr-only">Что делает это окно.</Dialog.Description>
    </Dialog.Header>

    <!-- body -->
  </Dialog.Content>
</Dialog.Root>
```

Open state is a `$bindable` prop on the modal component (`bind:open`); for a click-to-open trigger use `Dialog.Trigger`. There is **no `autoclose`** — close explicitly with `onclick={() => (open = false)}` or a `Dialog.Close`.

**Form state starts fresh on every open, without an effect.** Don't reset fields in an `$effect` on `open`; the Svelte docs call syncing state in effects an anti-pattern ([`$effect`, "When not to use"](https://svelte.dev/docs/svelte/$effect#When-not-to-use-$effect)). Tie the state's lifetime to the open dialog instead:

- **A modal mounted per row** (the schedule's subscribe/unsubscribe/move dialogs) is already wrapped in `{#if open}` by its parent, so the whole component, state included, is new each time.
- **A modal mounted once** (the profile's edit-profile, password and email dialogs) keeps its mutation in the modal and moves the form into a `…Form.svelte` child rendered inside `Dialog.Content`, which bits-ui unmounts on close. The mutation stays in the modal so `isPending` keeps guarding against a double submit across a close and reopen; the form awaits it through an `onSave`-style prop (`mutateAsync`, per [ADR-0022](../adr/0022-createmutation-for-writes.md)). A field seeded from a prop snapshots it with `untrack`, so a background refetch doesn't overwrite what's being typed.

### Confirmations: AlertDialog

A modal that confirms an action — especially an irreversible one (the schedule broadcasts fire un-recallable pushes) — uses `AlertDialog`, not `Dialog`. It carries `role="alertdialog"` and, unlike `Dialog`, **does not dismiss on an outside click** (bits-ui defaults `interactOutsideBehavior` to `"ignore"`), so the user must make an explicit choice. Focus lands on the first focusable control, so put `AlertDialog.Cancel` before the confirm in the DOM — the safe choice gets focus (WAI-ARIA APG).

Keep the **library's default layout** — centered header, stacked buttons on mobile — deliberately. It reads as a distinct "stop and decide" surface, and matching the app's left-aligned `Dialog` shape would mean fighting the component's `data-size` widths with `!important`. Do not re-add width/alignment overrides.

```svelte
<AlertDialog.Root bind:open>
  <AlertDialog.Content>
    <AlertDialog.Header>
      <AlertDialog.Title class="flex items-center gap-2">…</AlertDialog.Title>
      <AlertDialog.Description>{message}</AlertDialog.Description>
    </AlertDialog.Header>
    <AlertDialog.Footer>
      <AlertDialog.Cancel>Отмена</AlertDialog.Cancel>
      <AlertDialog.Action variant="destructive" onclick={onconfirm}>Удалить</AlertDialog.Action>
    </AlertDialog.Footer>
  </AlertDialog.Content>
</AlertDialog.Root>
```

`AlertDialog.Action` and `AlertDialog.Cancel` **close on click on their own** (via `bind:open`). That suits a confirm whose work is fired by the parent (errors surface as a toast there). But when the modal fires the request itself and must **stay open on failure** to show an in-dialog error, use a plain `<Button>` for the confirm instead of `AlertDialog.Action` — Action would auto-close and drop the message (see `UnsubscribeModal`).

### Footer: non-form Dialog actions

A `Dialog` whose primary content is neither a form nor a confirmation (a picker, an info panel with a CTA — `SubscribeModal`, `VkNotificationsModal`) puts its action row in `Dialog.Footer`, closing explicitly:

```svelte
<Dialog.Footer class="flex flex-row justify-end gap-2">
  <Button type="button" variant="outline" onclick={() => (open = false)}>Отмена</Button>
  <Button type="button" onclick={handleSubmit}>Подписаться</Button>
</Dialog.Footer>
```

### Form modals: submit button stays in body

When the modal contains a real `<form onsubmit={...}>`, put the submit button **inside the form** in the body — not in `Dialog.Footer`. This keeps the button in the form flow. Pair it with a `Dialog.Close` Cancel in one row (`flex flex-col-reverse gap-2 sm:grid sm:grid-cols-2`, Cancel first in the DOM), the same pairing the footer above uses: a sheet whose only button commits implies committing is the only way out ([Apple HIG, Sheets](https://developer.apple.com/design/human-interface-guidelines/sheets)), and the X at the top is out of thumb reach on a phone. A read-only dialog keeps just the X. A later step of a multi-step form (the email code step) may skip it rather than show a third button. Lay the fields out with `Field.FieldGroup` + `Field.Field` (see [component preferences](styling.md) and the `shadcn-svelte` skill), not raw `div`s.

### Destructive actions

Destructive confirm buttons use `variant="destructive"`. Always pair with a neutral cancel (`variant="outline"`).

### Curly-quote hazard

Never copy-paste class attribute values from rich-text sources. Unicode curly quotes `"` `"` (U+201C/U+201D) look identical to straight quotes but break Svelte's attribute parser, causing cryptic "Object literal" TypeScript errors. Always verify with `cat -A` if type-check fails on a class attribute.
