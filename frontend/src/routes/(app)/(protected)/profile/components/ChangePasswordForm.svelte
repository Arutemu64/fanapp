<script lang="ts">
	import CircleCheck from '@lucide/svelte/icons/circle-check';
	import CircleX from '@lucide/svelte/icons/circle-x';

	import type { ChangePasswordRequest } from '#lib/api/generated/index.js';

	import { getApiErrorDetail } from '#lib/api/errors.js';
	import FormError from '#lib/components/FormError.svelte';
	import PasswordInput from '#lib/components/PasswordInput.svelte';
	import { Button } from '#lib/components/ui/button/index.js';
	import * as Dialog from '#lib/components/ui/dialog/index.js';
	import * as Field from '#lib/components/ui/field/index.js';
	import { Spinner } from '#lib/components/ui/spinner/index.js';
	import { m } from '#lib/paraglide/messages.js';

	interface Props {
		hasPassword: boolean;
		email: string | null;
		pending: boolean;
		onSave: (body: ChangePasswordRequest) => Promise<void>;
	}

	let { hasPassword, email, pending, onSave }: Props = $props();

	let oldPassword = $state('');
	let newPassword = $state('');
	let formError = $state('');
	let newPasswordError = $state('');

	const MIN_PASSWORD_LENGTH = 15;
	const MAX_PASSWORD_LENGTH = 128;

	let hasMinLength = $derived(Array.from(newPassword.trim()).length >= MIN_PASSWORD_LENGTH);
	let withinMaxLength = $derived(newPassword.length <= MAX_PASSWORD_LENGTH);
	let isValid = $derived(hasMinLength && withinMaxLength);

	async function handleSubmit(e: Event) {
		e.preventDefault();

		if (!isValid) {
			newPasswordError = m.password_length_range({
				min: MIN_PASSWORD_LENGTH,
				max: MAX_PASSWORD_LENGTH
			});
			return;
		}

		const body: ChangePasswordRequest = {
			...(hasPassword && { oldPassword }),
			newPassword
		};

		try {
			await onSave(body);
		} catch (error) {
			formError = getApiErrorDetail(error) ?? m.password_change_failed();
		}
	}
</script>

<form onsubmit={handleSubmit} class="flex flex-col gap-4">
	{#if email}
		<input
			type="text"
			name="username"
			autocomplete="username"
			value={email}
			readonly
			tabindex={-1}
			aria-hidden="true"
			class="sr-only"
		/>
	{/if}
	<FormError message={formError} />

	<Field.FieldGroup class="gap-4">
		{#if hasPassword}
			<Field.Field>
				<Field.FieldLabel for="oldPassword">{m.password_old_label()}</Field.FieldLabel>
				<PasswordInput
					id="oldPassword"
					name="current_password"
					autocomplete="current-password"
					revealLabel={m.password_old_reveal()}
					bind:value={oldPassword}
					oninput={() => (formError = '')}
				/>
			</Field.Field>
		{/if}
		<Field.Field data-invalid={newPasswordError ? true : undefined}>
			<Field.FieldLabel for="newPassword">{m.password_new_label()}</Field.FieldLabel>
			<PasswordInput
				id="newPassword"
				name="newPassword"
				autocomplete="new-password"
				revealLabel={m.field_new_password()}
				maxlength={MAX_PASSWORD_LENGTH}
				color={newPasswordError ? 'red' : undefined}
				bind:value={newPassword}
				oninput={() => {
					formError = '';
					newPasswordError = '';
				}}
			/>
			{#if newPasswordError}
				<Field.FieldError>{newPasswordError}</Field.FieldError>
			{/if}

			<ul class="mt-1 flex flex-col gap-1">
				<li
					class="flex items-center gap-2 text-sm {hasMinLength
						? 'text-success'
						: 'text-muted-foreground'}"
				>
					{#if hasMinLength}
						<CircleCheck class="size-4 shrink-0" />
					{:else}
						<CircleX class="size-4 shrink-0" />
					{/if}
					{m.validation_min_chars({ count: MIN_PASSWORD_LENGTH })}
				</li>
			</ul>
		</Field.Field>
	</Field.FieldGroup>

	<div class="flex flex-col-reverse gap-2 sm:grid sm:grid-cols-2">
		<Dialog.Close>
			{#snippet child({ props })}
				<Button variant="outline" {...props}>{m.common_cancel()}</Button>
			{/snippet}
		</Dialog.Close>
		<Button type="submit" disabled={pending}>
			{#if pending}
				<Spinner data-icon="inline-start" />
				{m.common_saving()}
			{:else}
				{hasPassword ? m.password_change_action() : m.password_set_action()}
			{/if}
		</Button>
	</div>
</form>
