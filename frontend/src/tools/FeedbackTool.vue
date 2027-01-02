<script setup lang="ts">
import { useInfiniteQuery } from '@tanstack/vue-query';
import { computed, proxyRefs } from 'vue';

import type { ListFeedbackResponse } from '#lib/api/generated/index.js';

import { listFeedbackInfiniteOptions } from '#lib/api/generated/@tanstack/vue-query.gen.js';
import { pagination } from '#lib/api/pagination.js';
import { useMinuteClock } from '#lib/composables/useMinuteClock.js';
import { useQueryView } from '#lib/composables/useQueryView.js';
import { m } from '#lib/paraglide/messages.js';
import { formatRelativeTime } from '#lib/utils/formatters.js';

import QueryState from '../components/QueryState.vue';
import PagedList from './PagedList.vue';
const query = proxyRefs(
	useInfiniteQuery({
		...listFeedbackInfiniteOptions({ query: { limit: 20 } }),
		...pagination<ListFeedbackResponse>()
	})
);
const view = useQueryView(query, m.feedback_load_failed());
const items = computed(() => query.data?.pages.flatMap((page) => page.feedback) ?? []);
const now = useMinuteClock();
</script>
<template>
	<p>{{ m.tool_feedback_page_description() }}</p>
	<QueryState :view="view">
		<p v-if="!items.length" class="hint">{{ m.feedback_empty() }}</p>
		<PagedList v-else :query="query" :error-message="m.feedback_load_failed()">
			<li v-for="item in items" :key="item.id" class="space-y-2 p-4">
				<div class="flex flex-wrap justify-between gap-2">
					<strong>{{ item.user.username }}</strong><span class="hint">{{
						formatRelativeTime(item.createdAt, now)
					}}</span>
				</div>
				<p class="whitespace-pre-line">{{ item.text }}</p>
			</li>
		</PagedList>
	</QueryState>
</template>
