<script lang="ts">
	import Mail from '@lucide/svelte/icons/mail';
	import Shield from '@lucide/svelte/icons/shield';
	import { createMutation, useQueryClient } from '@tanstack/svelte-query';

	import type { CurrentUserResponse, SocialProvider } from '#lib/api/generated/index.js';

	import {
		getCurrentUserQueryKey,
		logoutMutation,
		startAccountLinkMutation,
		unlinkSocialAccountMutation
	} from '#lib/api/generated/@tanstack/svelte-query.gen.js';
	import MenuGroup from '#lib/components/MenuGroup.svelte';
	import { Button } from '#lib/components/ui/button/index.js';
	import * as Item from '#lib/components/ui/item/index.js';
	import { SOCIAL_PROVIDER_PRESENTATION } from '#lib/data/socialProviders.js';
	import { m } from '#lib/paraglide/messages.js';
	import { getSession } from '#lib/services/session.js';
	import { getToastService } from '#lib/services/toasts.svelte.js';
	import { offlineWriteGate } from '#lib/utils/offlineAction.js';

	import ChangeEmailModal from './ChangeEmailModal.svelte';
	import ChangePasswordModal from './ChangePasswordModal.svelte';
	import SettingsSection from './SettingsSection.svelte';
	import SocialConnectionRow from './SocialConnectionRow.svelte';

	interface Props {
		user: CurrentUserResponse;
		enabledProviders: SocialProvider[];
	}

	let { user, enabledProviders }: Props = $props();
	const queryClient = useQueryClient();
	const session = getSession();
	const signOut = createMutation(() => logoutMutation());
	const link = createMutation(() => startAccountLinkMutation());

	async function signInAgain() {
		try {
			await signOut.mutateAsync({});
			await session.expired();
		} catch (error) {
			toastService.error(error);
		}
	}

	async function connectProvider(provider: SocialProvider) {
		try {
			const result = await link.mutateAsync({ path: { provider } });
			window.location.assign(result.authorizationUrl);
		} catch (error) {
			toastService.error(error);
		}
	}

	const offlineGate = offlineWriteGate();

	let changePasswordModalOpen = $state(false);
	let changeEmailModalOpen = $state(false);
	const toastService = getToastService();
	let emailStatus = $derived(user.email ?? m.signin_email_missing());
	let passwordStatus = $derived.by(() => {
		if (!user.email) return m.error_user_has_no_email();
		return user.hasPassword ? m.signin_password_set() : m.status_not_set();
	});
	let emailButtonVariant = $derived<'outline' | 'default'>(user.email ? 'outline' : 'default');

	let linkedProviders = $derived(user.socialIdentities.map((si) => si.provider));

	let connectionRows = $derived([
		...enabledProviders,
		...linkedProviders.filter((provider) => !enabledProviders.includes(provider))
	]);

	const unlinkMutation = createMutation(() => ({
		...unlinkSocialAccountMutation(),
		onSuccess: refreshUser
	}));

	function refreshUser() {
		return queryClient.invalidateQueries({ queryKey: getCurrentUserQueryKey() });
	}

	async function unlinkProvider(provider: SocialProvider) {
		const { name } = SOCIAL_PROVIDER_PRESENTATION[provider];

		try {
			await unlinkMutation.mutateAsync({ path: { provider } });
		} catch (error) {
			toastService.error(error);
			return;
		}
		toastService.add(m.social_unlinked_toast({ name }), 'success');
	}
</script>

<SettingsSection title={m.signin_title()} description={m.signin_description()}>
	<MenuGroup class="divide-y divide-border">
		<Item.Root class="rounded-none">
			<Item.Media class="size-9 rounded-lg bg-muted text-muted-foreground">
				<Mail class="size-5" aria-hidden="true" />
			</Item.Media>
			<Item.Content class="min-w-0">
				<Item.Title class="text-base">{m.email_label()}</Item.Title>
				<Item.Description class="line-clamp-none wrap-anywhere">{emailStatus}</Item.Description>
			</Item.Content>
			<Item.Actions>
				<Button
					variant={emailButtonVariant}
					size="sm"
					class="min-h-11"
					aria-disabled={offlineGate.blocked}
					onclick={offlineGate.guard(() => (changeEmailModalOpen = true))}
				>
					{user.email ? m.common_change() : m.common_add()}
				</Button>
			</Item.Actions>
		</Item.Root>

		<Item.Root class="rounded-none">
			<Item.Media class="size-9 rounded-lg bg-muted text-muted-foreground">
				<Shield class="size-5" aria-hidden="true" />
			</Item.Media>
			<Item.Content class="min-w-0">
				<Item.Title class="text-base">{m.password_label()}</Item.Title>
				<Item.Description>{passwordStatus}</Item.Description>
			</Item.Content>
			<Item.Actions>
				<Button
					variant="outline"
					size="sm"
					class="min-h-11"
					aria-disabled={offlineGate.blocked}
					disabled={!user.email}
					onclick={offlineGate.guard(() => (changePasswordModalOpen = true))}
				>
					{user.hasPassword ? m.password_change_action() : m.password_set_action()}
				</Button>
			</Item.Actions>
		</Item.Root>

		{#each connectionRows as provider (provider)}
			{const meta = $derived(SOCIAL_PROVIDER_PRESENTATION[provider])}
			{const Icon = $derived(meta.icon)}
			<SocialConnectionRow
				label={meta.name}
				connected={linkedProviders.includes(provider)}
				onConnect={() => connectProvider(provider)}
				connecting={link.isPending}
				unlinkPrompt={m.social_unlink_confirm({ name: meta.name })}
				canUnlink={user.socialIdentities.some(
					(identity) => identity.provider === provider && identity.canUnlink
				)}
				onUnlink={() => unlinkProvider(provider)}
			>
				{#snippet icon()}
					<Icon class="size-5" aria-hidden="true" />
				{/snippet}
			</SocialConnectionRow>
		{/each}
	</MenuGroup>
	{#if !user.recentlyAuthenticated}
		<p class="text-sm text-muted-foreground">{m.error_reauthentication_required()}</p>
	{/if}
	<Button
		variant="outline"
		class="min-h-11"
		disabled={signOut.isPending}
		aria-disabled={offlineGate.blocked}
		onclick={offlineGate.guard(() => void signInAgain())}
	>
		{m.signin_again()}
	</Button>
</SettingsSection>

<ChangePasswordModal
	bind:open={changePasswordModalOpen}
	hasPassword={user.hasPassword}
	canRecoverPassword={user.canRecoverPassword}
	email={user.email}
/>

<ChangeEmailModal bind:open={changeEmailModalOpen} currentEmail={user.email} />
