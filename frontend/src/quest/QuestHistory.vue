<script setup lang="ts">
import { useInfiniteQuery } from '@tanstack/vue-query';
import { storeToRefs } from 'pinia';
import { computed, useTemplateRef } from 'vue';

import { questHistoryFeedOptions } from '#lib/api/offlineQueries.js';
import { useMinuteClock } from '#lib/composables/useMinuteClock.js';
import { useQueryView } from '#lib/composables/useQueryView.js';
import { m } from '#lib/paraglide/messages.js';
import { useSessionStore } from '#lib/stores/session.js';
import { formatRelativeTime } from '#lib/utils/formatters.js';

import EmptyState from '../components/EmptyState.vue';
import LoadMoreButton from '../components/LoadMoreButton.vue';
import QueryState from '../components/QueryState.vue';

const { reachable } = storeToRefs(useSessionStore());
const query = useInfiniteQuery(questHistoryFeedOptions());
const { data, hasNextPage, isFetching, isFetchingNextPage, fetchNextPage } = query;
const view = useQueryView(query, m.quest_history_failed(), 'cached');
const awards = computed(() => data.value?.pages.flatMap((page) => page.awards) ?? []);
const now = useMinuteClock();
const list = useTemplateRef('list');
</script>

<template>
	<QueryState :view="view">
		<template #offline
			><EmptyState :title="m.quest_history_offline_title()" :message="m.quest_offline_message()"
		/></template>
		<EmptyState v-if="!awards.length" :message="m.quest_history_empty()" />
		<ol v-else ref="list" class="panel divide-y">
			<li v-for="award in awards" :key="award.id" class="menu-row">
				<div class="min-w-0 flex-1 wrap-anywhere">
					{{ award.message }}
					<p class="hint">{{ formatRelativeTime(award.createdAt, now) }}</p>
				</div>
				<div class="text-end">
					<span :class="{ 'line-through': award.cancelledAt }"
						>+{{ m.quest_points({ count: award.amount }) }}</span
					>
					<p v-if="award.cancelledAt" class="hint">{{ m.quest_history_cancelled() }}</p>
				</div>
			</li>
		</ol>
		<LoadMoreButton
			v-if="reachable"
			:list="list"
			:has-next-page="hasNextPage"
			:is-fetching="isFetching"
			:is-fetching-next-page="isFetchingNextPage"
			:fetch-next-page="() => fetchNextPage()"
			:error-message="m.quest_history_failed()"
		/>
	</QueryState>
</template>
