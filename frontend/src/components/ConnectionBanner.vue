<script setup lang="ts">
import { useIsFetching, useMutationState } from '@tanstack/vue-query';
import { useAsyncState, useOnline, useTimeout, useTimeoutFn } from '@vueuse/core';
import { storeToRefs } from 'pinia';
import { computed, shallowRef, watch } from 'vue';

import { isWaitingWrite } from '#lib/api/writeQueue.js';
import { m } from '#lib/paraglide/messages.js';
import { useSessionStore } from '#lib/stores/session.js';

const MIN_DISPLAY_MS = 4000;
const RESTORED_DISPLAY_MS = 3000;
const session = useSessionStore();
const { reachable } = storeToRefs(session);
const online = useOnline();
const fetching = useIsFetching({ type: 'active' });
const queue = useMutationState({ filters: { predicate: isWaitingWrite } });
const { isLoading: retrying, executeImmediate: retry } = useAsyncState(
	() => session.reconnect(),
	undefined,
	{ immediate: false }
);
const phase = shallowRef<'offline' | 'updating' | 'restored' | 'hidden'>('hidden');
const hold = useTimeout(MIN_DISPLAY_MS, { controls: true, immediate: false });
const hide = useTimeoutFn(
	() => {
		phase.value = 'hidden';
	},
	RESTORED_DISPLAY_MS,
	{ immediate: false }
);
const offlineLabel = shallowRef('');
watch(
	[reachable, online],
	([ok, deviceOnline]) => {
		if (ok) return;
		hide.stop();
		offlineLabel.value = deviceOnline ? m.connection_no_server() : m.connection_no_internet();
		phase.value = 'offline';
		hold.start();
	},
	{ immediate: true }
);
watch([reachable, hold.isPending, fetching], ([ok, waiting, reads]) => {
	if (!ok || waiting || phase.value === 'hidden' || phase.value === 'restored') return;
	phase.value = reads ? 'updating' : 'restored';
	if (!reads) hide.start();
});
const message = computed(() => {
	if (phase.value === 'offline') return offlineLabel.value;
	if (phase.value === 'updating') return m.connection_updating();
	if (phase.value === 'restored') return m.connection_restored();
	return '';
});
</script>

<template>
	<div
		class="flex items-center gap-2 text-sm"
		:class="{
			'min-h-11 px-4 py-2': message,
			'bg-warning/10 text-warning': phase === 'offline',
			'bg-info/10 text-info': phase === 'updating',
			'bg-success/10 text-success': phase === 'restored'
		}"
	>
		<p role="status" class="flex-1">
			{{ message }}
			<span v-if="phase === 'offline' && queue.length" class="block text-xs">{{
				m.connection_queued({ count: queue.length })
			}}</span>
		</p>
		<button
			v-if="!reachable"
			type="button"
			class="quiet -my-2"
			:disabled="retrying"
			@click="retry()"
		>
			{{ m.common_retry() }}
		</button>
	</div>
</template>
