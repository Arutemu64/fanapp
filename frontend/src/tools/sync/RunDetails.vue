<script setup lang="ts">
import { useIntervalFn, useTimestamp } from '@vueuse/core';
import { computed, watch } from 'vue';

import type { SyncRunResponse } from '#lib/api/generated/index.js';

import { m } from '#lib/paraglide/messages.js';
import { formatDuration, formatFestivalDateTime } from '#lib/utils/formatters.js';
const { run } = defineProps<{ run: SyncRunResponse }>();
const {
	timestamp: now,
	resume,
	pause
} = useTimestamp({
	controls: true,
	scheduler: (cb) => useIntervalFn(cb, 1000, { immediate: false, immediateCallback: true })
});
watch(
	() => run.status,
	(status) => {
		if (status === 'running') resume();
		else pause();
	},
	{ immediate: true }
);
const duration = computed(() => {
	if (!run.startedAt) return '';
	const end = run.finishedAt ? Date.parse(run.finishedAt) : now.value;
	return formatDuration((end - Date.parse(run.startedAt)) / 1000);
});
const labels = {
	pending: m.status_queued(),
	running: m.status_running(),
	finished: m.status_done(),
	failed: m.status_error()
};
const triggers = { scheduled: m.sync_scheduled(), manual: m.sync_manual(), cli: m.sync_cli() };
</script>

<template>
	<div class="space-y-1 py-2">
		<strong role="status">{{ labels[run.status] }}</strong>
		<p class="hint">
			<span v-if="run.trigger">{{ triggers[run.trigger] }} · </span
			>{{
				run.status === 'pending'
					? m.sync_queued_at({ when: formatFestivalDateTime(run.createdAt) })
					: formatFestivalDateTime(run.finishedAt ?? run.startedAt ?? run.createdAt)
			}}
		</p>
		<p v-if="duration" class="hint">{{ m.sync_duration({ duration }) }}</p>
		<p v-if="run.result">{{ run.result }}</p>
		<p v-else-if="run.newTickets !== null && run.revokedTickets !== null">
			{{ m.sync_partial({ added: run.newTickets, revoked: run.revokedTickets }) }}
		</p>
		<p v-if="run.error" role="alert">{{ run.error }}</p>
	</div>
</template>
