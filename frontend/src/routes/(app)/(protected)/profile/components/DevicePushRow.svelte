<script lang="ts">
	import { createMutation, useQueryClient } from '@tanstack/svelte-query';
	import { onMount } from 'svelte';

	import {
		createPushSubscriptionMutation,
		deletePushSubscriptionMutation,
		getCurrentUserQueryKey
	} from '#lib/api/generated/@tanstack/svelte-query.gen.js';
	import { checkPushSubscription } from '#lib/api/generated/index.js';
	import SwitchRow from '#lib/components/SwitchRow.svelte';
	import { m } from '#lib/paraglide/messages.js';
	import { trackEvent } from '#lib/services/analytics.js';
	import { PushDevice, type PushToggleOutcome } from '#lib/services/pushDevice.svelte.js';
	import { getPwaService } from '#lib/services/pwa.svelte.js';
	import { getToastService } from '#lib/services/toasts.svelte.js';
	import { offlineWriteGate } from '#lib/utils/offlineAction.js';

	let { vapidKey }: { vapidKey?: string | null } = $props();
	const queryClient = useQueryClient();
	const pwa = getPwaService();
	const toastService = getToastService();
	const offlineGate = offlineWriteGate();

	function refreshUser() {
		return queryClient.invalidateQueries({ queryKey: getCurrentUserQueryKey() });
	}

	const pushSubscribeMutation = createMutation(() => ({
		...createPushSubscriptionMutation(),
		onSuccess: () => {
			trackEvent('push-enable');
			return refreshUser();
		}
	}));
	const pushUnsubscribeMutation = createMutation(() => ({
		...deletePushSubscriptionMutation(),
		onSuccess: () => {
			trackEvent('push-disable');
			return refreshUser();
		}
	}));
	let blockedHint = $derived.by(() => {
		if (!pwa.isInstalled) {
			return m.push_blocked_browser();
		}
		if (pwa.isApplePlatform) {
			return m.push_off_device();
		}
		return m.push_off_phone();
	});

	const pushDevice = new PushDevice({
		vapidKey: () => vapidKey,
		backend: {
			async isRegistered(endpoint) {
				const { data } = await checkPushSubscription({ body: { endpoint } });
				return data?.subscribed ?? false;
			},
			async register(registration) {
				await pushSubscribeMutation.mutateAsync({ body: registration });
			},
			async unregister(endpoint) {
				await pushUnsubscribeMutation.mutateAsync({ body: { endpoint } });
			}
		}
	});

	onMount(() => {
		void pushDevice.refresh();
	});

	const toggleFailureCopy: Record<Exclude<PushToggleOutcome, 'enabled' | 'disabled'>, string> = {
		unsupported: m.push_status_unsupported(),
		unavailable: m.push_status_unavailable(),
		blocked: m.push_status_blocked(),
		'not-granted': m.push_status_not_granted(),
		incomplete: m.push_error_incomplete(),
		rejected: m.push_error_rejected(),
		failed: m.push_error_failed(),
		'disable-failed': m.push_error_disable_failed()
	};

	async function toggleSubscription() {
		if (pushDevice.state !== 'on' && pwa.pushRequiresInstall && !pwa.isInstalled) {
			pwa.showInstallDialog();
			return;
		}

		const outcome = await pushDevice.toggle();
		if (outcome !== 'enabled' && outcome !== 'disabled') {
			toastService.add(toggleFailureCopy[outcome], 'error');
		}
	}
</script>

<SwitchRow
	id="push-this-device"
	title={m.push_this_device_title()}
	description={m.push_this_device_description()}
	checked={pushDevice.state === 'on'}
	disabled={pushDevice.isBusy ||
		pushDevice.state === 'unsupported' ||
		(!vapidKey && pushDevice.state !== 'on')}
	blocked={offlineGate.blocked}
	onCheckedChange={offlineGate.guard(() => {
		void toggleSubscription();
	})}
>
	{#if pushDevice.state === 'unsupported'}
		<p class="mt-2 text-sm leading-relaxed text-muted-foreground">
			{m.push_open_in_browser()}
		</p>
	{:else if !vapidKey && pushDevice.state !== 'on'}
		<p class="mt-2 text-sm text-muted-foreground">{m.push_status_unavailable()}</p>
	{:else if pushDevice.state === 'blocked'}
		<p class="mt-2 text-sm leading-relaxed text-destructive">{blockedHint}</p>
	{/if}
</SwitchRow>
