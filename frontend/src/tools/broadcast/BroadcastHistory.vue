<script setup lang="ts">
import { useInfiniteQuery, useMutation, useQueryClient } from '@tanstack/vue-query';
import { computed, proxyRefs, shallowRef } from 'vue';
import { toast } from 'vue-sonner';

import type { ListBroadcastsResponse } from '#lib/api/generated/index.js';

import { getApiErrorDetail } from '#lib/api/errors.js';
import {
	cancelBroadcastMutation,
	listBroadcastsInfiniteOptions,
	listBroadcastsQueryKey
} from '#lib/api/generated/@tanstack/vue-query.gen.js';
import { pagination } from '#lib/api/pagination.js';
import { useQueryView } from '#lib/composables/useQueryView.js';
import { BROADCAST_PAGE_SIZE } from '#lib/constants/notifications.js';
import { m } from '#lib/paraglide/messages.js';
import { formatFestivalDateTime } from '#lib/utils/formatters.js';

import QueryState from '../../components/QueryState.vue';
import AlertDialogModal from '../../components/ui/AlertDialogModal.vue';
import PagedList from '../PagedList.vue';
import { audience } from './audience.js';
const query = proxyRefs(
	useInfiniteQuery({
		...listBroadcastsInfiniteOptions({ query: { limit: BROADCAST_PAGE_SIZE } }),
		...pagination<ListBroadcastsResponse>(),
		refetchInterval: (q) =>
			q.state.data?.pages.some((page) => page.mailings.some((item) => item.status === 'pending'))
				? 3000
				: false
	})
);
const view = useQueryView(query, m.broadcast_history_load_failed());
const items = computed(() => query.data?.pages.flatMap((page) => page.mailings) ?? []);
const statuses = {
	pending: m.status_queued(),
	finished: m.mailing_status_finished(),
	failed: m.status_error(),
	cancelled: m.mailing_status_cancelled()
};
const client = useQueryClient();
const selected = shallowRef('');
const { mutate, isPending } = useMutation({
	...cancelBroadcastMutation(),
	onSuccess: () => toast.success(m.broadcast_cancelled()),
	onError: (err) => toast.error(getApiErrorDetail(err) ?? m.broadcast_cancel_failed()),
	onSettled: () => {
		selected.value = '';
		return client.invalidateQueries({ queryKey: listBroadcastsQueryKey() });
	}
});
</script>
<template>
	<h2 class="text-section">{{ m.broadcast_history_title() }}</h2>
	<QueryState :view="view">
		<p v-if="!items.length" class="hint">{{ m.broadcast_history_empty() }}</p>
		<PagedList v-else :query="query" :error-message="m.broadcast_history_load_failed_toast()">
			<li v-for="item in items" :key="item.id" class="space-y-2 p-4">
				<div class="flex flex-wrap justify-between gap-2">
					<strong>{{ statuses[item.status] }}</strong><span class="hint">{{
						formatFestivalDateTime(item.createdAt)
					}}</span>
				</div>
				<p v-if="item.body" class="whitespace-pre-line">{{ item.body }}</p>
				<p class="hint">
					{{ item.roles.map((role) => audience[role]()).join(', ') }}
					<span v-if="item.totalCount">{{
						m.broadcast_recipients({ count: item.totalCount })
					}}</span>
				</p>
				<button
					v-if="item.status !== 'cancelled'"
					type="button"
					class="secondary"
					:disabled="isPending"
					@click="selected = item.id"
				>
					{{ m.broadcast_recall() }}
				</button>
			</li>
		</PagedList>
		<AlertDialogModal
			:open="!!selected"
			:title="m.broadcast_recall_title()"
			@update:open="selected = ''"
		>
			<template #description>{{ m.broadcast_recall_description() }}</template>
			<template #actions
				><button
					type="button"
					class="action"
					:disabled="isPending"
					@click="mutate({ path: { mailingId: selected } })"
				>
					{{ m.broadcast_recall_confirm() }}
				</button></template
			>
		</AlertDialogModal>
	</QueryState>
</template>
