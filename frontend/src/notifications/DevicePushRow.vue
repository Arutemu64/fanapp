<script setup lang="ts">
import { useDocumentVisibility } from '@vueuse/core';
import { storeToRefs } from 'pinia';
import { computed, watch } from 'vue';
import { toast } from 'vue-sonner';

import { useOfflineWriteGate } from '#lib/composables/useOfflineWriteGate.js';
import { m } from '#lib/paraglide/messages.js';
import { useInstall } from '#lib/services/install.js';
import {
	createApiPushBackend,
	type PushToggleOutcome,
	usePushDevice
} from '#lib/services/pushDevice.js';
import { useSessionStore } from '#lib/stores/session.js';

import SwitchRow from '../components/ui/SwitchRow.vue';

const { vapidKey = null } = defineProps<{ vapidKey?: string | null }>();
const { user } = storeToRefs(useSessionStore());
const owner = user.value?.id;
const { blocked, guard } = useOfflineWriteGate();
const { available, installed, install } = useInstall();
const device = usePushDevice({
	vapidKey: () => vapidKey,
	backend: createApiPushBackend(() => user.value?.id === owner)
});
const { state, isBusy } = device;
const visible = useDocumentVisibility();
watch(
	[visible, blocked],
	([visibility, offline]) => {
		if (!offline && visibility === 'visible') void device.refresh();
	},
	{ immediate: true }
);
const failures: Record<Exclude<PushToggleOutcome, 'enabled' | 'disabled'>, string> = {
	unsupported: m.push_status_unsupported(),
	unavailable: m.push_status_unavailable(),
	blocked: m.push_status_blocked(),
	'not-granted': m.push_status_not_granted(),
	incomplete: m.push_error_incomplete(),
	rejected: m.push_error_rejected(),
	failed: m.push_error_failed(),
	'disable-failed': m.push_error_disable_failed()
};
const toggle = guard(async () => {
	const result = await device.toggle();
	if (result !== 'enabled' && result !== 'disabled' && user.value?.id === owner)
		toast.error(failures[result]);
});
const hint = computed(() => {
	if (state.value === 'unsupported') return failures.unsupported;
	if (state.value === 'blocked')
		return installed.value ? m.push_off_device() : m.push_blocked_browser();
	if (!vapidKey && state.value !== 'on') return failures.unavailable;
	return m.push_this_device_description();
});
</script>

<template>
	<div>
		<SwitchRow
			:title="m.push_this_device_title()"
			:description="hint"
			:checked="state === 'on'"
			:disabled="(!blocked && isBusy) || state === 'unsupported' || (!vapidKey && state !== 'on')"
			:blocked="blocked"
			@change="toggle"
		/>
		<button
			v-if="available && state === 'unsupported'"
			type="button"
			class="quiet"
			@click="install"
		>
			{{ m.install_title() }}
		</button>
	</div>
</template>
