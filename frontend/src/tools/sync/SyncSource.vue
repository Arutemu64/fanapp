<script setup lang="ts">
import { useMutation, useQuery, useQueryClient } from '@tanstack/vue-query';
import { whenever } from '@vueuse/core';
import { v7 as uuidv7 } from 'uuid';
import { computed } from 'vue';
import { toast } from 'vue-sonner';

import type { SyncRunResponse, SyncSourceStatusResponse } from '#lib/api/generated/index.js';

import { getApiErrorDetail, gotNoApiAnswer } from '#lib/api/errors.js';
import {
	getSyncRunOptions,
	listSyncSourcesQueryKey,
	listTicketsQueryKey,
	requestSyncMutation
} from '#lib/api/generated/@tanstack/vue-query.gen.js';
import { m } from '#lib/paraglide/messages.js';
import { formatFestivalDateTime } from '#lib/utils/formatters.js';

import RunDetails from './RunDetails.vue';
const { source } = defineProps<{ source: SyncSourceStatusResponse }>();
const client = useQueryClient();
let requestId = uuidv7();
function refresh() {
	return client.invalidateQueries({ queryKey: listSyncSourcesQueryKey() });
}
function active(run?: SyncRunResponse | null) {
	return run?.status === 'pending' || run?.status === 'running';
}
const {
	mutate,
	isPending,
	data: accepted
} = useMutation({
	...requestSyncMutation(),
	onSuccess: () => {
		requestId = uuidv7();
	},
	onError: (err) => {
		if (!gotNoApiAnswer(err)) requestId = uuidv7();
		toast.error(getApiErrorDetail(err) ?? m.sync_request_conflict());
	},
	onSettled: refresh
});
function start() {
	if (source.recentRuns.some((run) => run.id === requestId)) requestId = uuidv7();
	mutate({ path: { source: source.source }, query: { requestId } });
}
const latest = computed(() => {
	const last = source.lastRun;
	if (
		accepted.value &&
		(!last || Date.parse(accepted.value.createdAt) > Date.parse(last.createdAt))
	)
		return accepted.value;
	return last;
});
const { data: polled } = useQuery(
	computed(() => ({
		...getSyncRunOptions({ path: { id: latest.value?.id ?? '' } }),
		enabled: active(latest.value),
		refetchInterval: (query: {
			state: { data: SyncRunResponse | undefined; dataUpdateCount: number };
		}) =>
			query.state.data && !active(query.state.data)
				? false
				: Math.min(5000 * 2 ** Math.max(0, query.state.dataUpdateCount - 1), 30000)
	}))
);
const run = computed(() =>
	active(latest.value) && polled.value?.id === latest.value?.id ? polled.value : latest.value
);
whenever(
	() => run.value?.finishedAt,
	() => {
		if (active(latest.value)) void refresh();
		if (source.source === 'tcloud')
			void client.invalidateQueries({ queryKey: listTicketsQueryKey() });
	}
);
</script>
<template>
	<section class="panel form-stack p-4">
		<h2 class="text-section">
			{{ source.source === 'tcloud' ? m.tickets_source_tcloud() : m.sync_cosplay_name() }}
		</h2>
		<p>{{ source.source === 'tcloud' ? m.sync_source_tickets() : m.sync_source_cosplay() }}</p>
		<p v-if="run?.status !== 'finished'" class="hint">
			{{
				source.lastSuccessAt
					? m.sync_last_run({ when: formatFestivalDateTime(source.lastSuccessAt) })
					: m.sync_never_run()
			}}
		</p>
		<RunDetails v-if="run" :run="run" />
		<button
			v-if="source.available"
			type="button"
			class="action"
			:disabled="isPending || active(run)"
			@click="start"
		>
			{{
				active(run) ? m.sync_running() : run?.status === 'failed' ? m.sync_retry() : m.sync_action()
			}}
		</button>
		<p v-else class="hint">{{ m.sync_not_configured() }}</p>
		<details v-if="source.recentRuns.length > 1">
			<summary class="min-h-11 cursor-pointer py-3">{{ m.sync_history() }}</summary>
			<RunDetails v-for="item in source.recentRuns.slice(1)" :key="item.id" :run="item" />
		</details>
	</section>
</template>
