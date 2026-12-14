<script lang="ts">
	import { resolve } from '$app/paths';
	import { ParaglideMessage } from '@inlang/paraglide-js-svelte';
	import { createMutation, createQuery, useQueryClient } from '@tanstack/svelte-query';

	import type { CurrentUserDto, UpdateUserSettingsInput } from '#lib/api/generated/index.js';
	import type { MessageTagProps } from '#lib/types/markup.js';

	import { getDeployment } from '#lib/api/deployment.js';
	import {
		getCurrentUserQueryKey,
		getPublicConfigOptions,
		sendTestNotificationMutation,
		updateCurrentUserSettingsMutation
	} from '#lib/api/generated/@tanstack/svelte-query.gen.js';
	import { enableTelegramNotifications, enableVkNotifications } from '#lib/api/generated/index.js';
	import MenuGroup from '#lib/components/MenuGroup.svelte';
	import SwitchRow from '#lib/components/SwitchRow.svelte';
	import { Button } from '#lib/components/ui/button/index.js';
	import { Spinner } from '#lib/components/ui/spinner/index.js';
	import { m } from '#lib/paraglide/messages.js';
	import { getToastService } from '#lib/services/toasts.svelte.js';
	import { offlineWriteGate } from '#lib/utils/offlineAction.js';
	import { getSocialProviderLabel } from '#lib/utils/users.js';

	import DevicePushRow from './DevicePushRow.svelte';
	import MessengerNotificationsDialog from './MessengerNotificationsDialog.svelte';
	import SettingsSection from './SettingsSection.svelte';

	interface Props {
		user: CurrentUserDto;
	}

	let { user }: Props = $props();
	const queryClient = useQueryClient();

	function refreshUser() {
		return queryClient.invalidateQueries({ queryKey: getCurrentUserQueryKey() });
	}

	const settingsMutation = createMutation(() => ({
		...updateCurrentUserSettingsMutation(),
		onSuccess: refreshUser
	}));
	const testMutation = createMutation(() => sendTestNotificationMutation());

	const offlineGate = offlineWriteGate();

	const toastService = getToastService();
	let hasVkAccount = $derived(
		user.social_identities.some((socialIdentity) => socialIdentity.provider === 'vk')
	);
	let receiveVk = $derived(hasVkAccount && user.settings.receive_vk_notifications);
	let hasTelegramAccount = $derived(
		user.social_identities.some((socialIdentity) => socialIdentity.provider === 'telegram')
	);
	let receiveTelegram = $derived(
		hasTelegramAccount && user.settings.receive_telegram_notifications
	);
	let showTelegramModal = $state(false);
	let vkDescription = $derived(
		hasVkAccount ? m.vk_notifications_on_description() : m.vk_notifications_connect_first()
	);
	let showVkModal = $state(false);
	const config = createQuery(() => getPublicConfigOptions());
	let channels = $derived(getDeployment(config.data)?.notifications);
	let vkGroupUrl = $derived(
		channels?.vk_group_id == null ? null : `https://vk.ru/write-${channels.vk_group_id}`
	);
	let telegramBotUrl = $derived(
		channels?.telegram_bot_username ? `https://t.me/${channels.telegram_bot_username}` : null
	);

	function updateSettings(nextSettings: Partial<UpdateUserSettingsInput>, rollback: () => void) {
		settingsMutation.mutate(
			{ body: nextSettings },
			{
				onError: () => {
					toastService.add(m.push_settings_update_failed(), 'error');
					rollback();
				}
			}
		);
	}

	// Switching a messenger on goes through its dialog: the server enables it only once it can write.
	function toggleReceiveTelegram(checked: boolean) {
		if (checked) {
			showTelegramModal = true;
			return;
		}
		receiveTelegram = false;
		updateSettings({ receive_telegram_notifications: false }, () => {
			receiveTelegram = hasTelegramAccount && user.settings.receive_telegram_notifications;
		});
	}

	function toggleReceiveVk(checked: boolean) {
		if (checked) {
			showVkModal = true;
			return;
		}
		receiveVk = false;
		updateSettings({ receive_vk_notifications: false }, () => {
			receiveVk = hasVkAccount && user.settings.receive_vk_notifications;
		});
	}

	function sendTestNotification() {
		testMutation.mutate(
			{},
			{
				onSuccess: () => {
					toastService.add(m.push_test_sent(), 'success');
				},
				onError: (error) => toastService.error(error, m.push_test_failed())
			}
		);
	}
</script>

<div class="flex flex-col gap-6">
	<p class="text-sm leading-5 text-muted-foreground">
		{m.push_settings_intro()}
	</p>

	<SettingsSection title={m.push_channels_title()}>
		<MenuGroup class="divide-y divide-border">
			<DevicePushRow vapidKey={channels?.vapid_public_key} />

			{#if hasTelegramAccount && channels?.telegram_enabled}
				<SwitchRow
					id="telegram-notifications"
					title={getSocialProviderLabel('telegram')}
					description={m.telegram_notifications_on_description()}
					checked={receiveTelegram}
					disabled={settingsMutation.isPending}
					blocked={offlineGate.blocked}
					onCheckedChange={offlineGate.guard(toggleReceiveTelegram)}
				/>
			{/if}

			{#if channels?.vk_enabled}
				<SwitchRow
					id="vk-notifications"
					title={m.social_vk()}
					description={vkDescription}
					checked={receiveVk}
					disabled={settingsMutation.isPending || !hasVkAccount}
					blocked={offlineGate.blocked}
					onCheckedChange={offlineGate.guard(toggleReceiveVk)}
				>
					<div class="flex flex-wrap gap-x-4">
						{#if !hasVkAccount}
							<a
								href={resolve('profile/account')}
								class="inline-flex min-h-11 items-center text-sm font-medium text-primary hover:underline"
							>
								{m.vk_connect()}
							</a>
						{/if}
						<button
							type="button"
							class="inline-flex min-h-11 items-center text-sm font-medium text-primary hover:underline"
							onclick={() => (showVkModal = true)}
						>
							{m.vk_how_it_works()}
						</button>
					</div>
				</SwitchRow>
			{/if}
		</MenuGroup>
	</SettingsSection>

	<div>
		<p class="mb-3 text-sm leading-relaxed text-muted-foreground">
			{m.push_test_hint()}
		</p>
		<Button
			variant="outline"
			class="w-full sm:w-auto"
			disabled={testMutation.isPending}
			aria-disabled={offlineGate.blocked}
			onclick={offlineGate.guard(sendTestNotification)}
		>
			{#if testMutation.isPending}
				<Spinner data-icon="inline-start" />
				{m.common_sending()}
			{:else}
				{m.push_test_action()}
			{/if}
		</Button>
	</div>
</div>

{#if channels?.vk_enabled}
	<MessengerNotificationsDialog
		bind:open={showVkModal}
		title={m.vk_modal_title()}
		intro={m.vk_modal_intro()}
		chatUrl={vkGroupUrl}
		chatLabel={m.vk_modal_open_community()}
		canCheck={hasVkAccount}
		enable={() => enableVkNotifications({ throwOnError: true })}
		enabledMessage={m.vk_enabled()}
	>
		{#snippet steps()}
			{#if !hasVkAccount}
				<li>
					<ParaglideMessage message={m.vk_modal_step_connect}>
						{#snippet link({ children }: MessageTagProps)}
							<a href={resolve('profile/account')} class="font-medium text-primary hover:underline">
								{@render children?.()}
							</a>
						{/snippet}
					</ParaglideMessage>
				</li>
			{/if}
			<li>{m.vk_modal_step_allow()}</li>
			{#if hasVkAccount}
				<li>{m.vk_modal_step_check()}</li>
			{/if}
		{/snippet}
	</MessengerNotificationsDialog>
{/if}

{#if channels?.telegram_enabled}
	<MessengerNotificationsDialog
		bind:open={showTelegramModal}
		title={m.telegram_modal_title()}
		intro={m.telegram_modal_intro()}
		chatUrl={telegramBotUrl}
		chatLabel={m.telegram_modal_open_bot()}
		canCheck={hasTelegramAccount}
		enable={() => enableTelegramNotifications({ throwOnError: true })}
		enabledMessage={m.telegram_enabled()}
	>
		{#snippet steps()}
			<li>{m.telegram_modal_step_unblock()}</li>
			<li>{m.telegram_modal_step_check()}</li>
		{/snippet}
	</MessengerNotificationsDialog>
{/if}
