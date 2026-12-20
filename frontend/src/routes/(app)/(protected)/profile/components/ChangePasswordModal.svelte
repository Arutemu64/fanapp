<script lang="ts">
	import Lock from '@lucide/svelte/icons/lock';
	import { createMutation, useQueryClient } from '@tanstack/svelte-query';

	import type { ChangePasswordRequest } from '#lib/api/generated/index.js';

	import { getApiErrorCode } from '#lib/api/errors.js';
	import {
		changeCurrentUserPasswordMutation,
		getCurrentUserQueryKey
	} from '#lib/api/generated/@tanstack/svelte-query.gen.js';
	import * as Dialog from '#lib/components/ui/dialog/index.js';
	import { m } from '#lib/paraglide/messages.js';
	import { getToastService } from '#lib/services/toasts.svelte.js';

	import ChangePasswordForm from './ChangePasswordForm.svelte';

	interface Props {
		open: boolean;
		hasPassword?: boolean;
		canRecoverPassword: boolean;
		email?: string | null;
	}

	let {
		open = $bindable(false),
		hasPassword = true,
		canRecoverPassword,
		email = null
	}: Props = $props();
	const queryClient = useQueryClient();
	const toastService = getToastService();

	const changePasswordMutation = createMutation(() => ({
		...changeCurrentUserPasswordMutation(),
		onSuccess: refreshAccount,
		onError: (error) => {
			if (canRecoverPassword && getApiErrorCode(error) === 'INCORRECT_PASSWORD') {
				refreshAccount();
			}
		}
	}));

	function refreshAccount() {
		void queryClient.invalidateQueries({ queryKey: getCurrentUserQueryKey() });
	}

	let dialogDescription = $derived(
		hasPassword ? m.password_modal_description_change() : m.password_modal_description_set()
	);

	async function save(body: ChangePasswordRequest) {
		await changePasswordMutation.mutateAsync({ body });
		toastService.add(hasPassword ? m.password_changed() : m.password_set_done(), 'success');
		open = false;
	}
</script>

<Dialog.Root bind:open>
	<Dialog.Content class="sm:max-w-md">
		<Dialog.Header>
			<Dialog.Title class="flex items-center gap-2">
				<Lock class="size-5 text-muted-foreground" />
				{hasPassword ? m.password_modal_title_change() : m.password_modal_title_set()}
			</Dialog.Title>
			<Dialog.Description class="sr-only">{dialogDescription}</Dialog.Description>
		</Dialog.Header>

		{#if hasPassword}
			<p class="text-sm text-muted-foreground">
				{canRecoverPassword ? m.signin_recovery_ready() : m.signin_recovery_hint()}
			</p>
		{/if}
		<ChangePasswordForm
			hasPassword={hasPassword && !canRecoverPassword}
			{email}
			pending={changePasswordMutation.isPending}
			onSave={save}
		/>
	</Dialog.Content>
</Dialog.Root>
