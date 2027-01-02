# Dialogs and confirmations

[Frontend guide](../frontend.md) · [All tasks](../README.md)

## 7. Modal Conventions

Use Reka UI's `DialogRoot` and the shared [DialogContent](../../frontend/src/components/ui/DialogContent.vue). Pass a short Russian title and description. The wrapper portals to the body, handles safe areas, scrolls the body and provides the close control. It appears at the bottom of a phone and in the center on larger screens.

Keep the opener available for focus return. Use a labelled trigger and test keyboard dismissal. Mount form state inside the content or reset it on open so a different record never inherits the last draft. Put a submit button inside its form, report errors beside the field and close only on success.

Use [AlertDialogModal](../../frontend/src/components/ui/AlertDialogModal.vue) for destructive actions. Name the affected item, explain the consequence and use a specific action verb. Keep cancellation available and prevent repeat submissions while a request runs.
