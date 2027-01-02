<script setup lang="ts">
import { useInfiniteQuery } from '@tanstack/vue-query';
import { useTitle } from '@vueuse/core';
import { storeToRefs } from 'pinia';
import { computed, proxyRefs, useTemplateRef } from 'vue';

import { notificationsFeedOptions } from '#lib/api/offlineQueries.js';
import { useMinuteClock } from '#lib/composables/useMinuteClock.js';
import { useQueryView } from '#lib/composables/useQueryView.js';
import { m } from '#lib/paraglide/messages.js';
import { useSessionStore } from '#lib/stores/session.js';
import { sanitizeNextPath } from '#lib/utils/auth.js';
import { formatRelativeTime } from '#lib/utils/formatters.js';

import EmptyState from '../components/EmptyState.vue';
import LoadMoreButton from '../components/LoadMoreButton.vue';
import QueryState from '../components/QueryState.vue';
import { groupByDay } from '../notifications/groupByDay';
import { useReadTracking } from '../notifications/useReadTracking';
useTitle(m.document_title({ title: m.notifications_title() }));
const { reachable } = storeToRefs(useSessionStore());
const query = proxyRefs(useInfiniteQuery(notificationsFeedOptions()));
const view = useQueryView(query, m.notifications_load_failed(), 'cached');
const loadedItems = computed(() => query.data?.pages.flatMap((page) => page.notifications));
const { isNew, showMarkAll, unread, isPending, markAll } = useReadTracking(loadedItems);
function destination(path: string | null) {
	const to = sanitizeNextPath(path);
	return to && to !== '/notifications' ? to : null;
}
const entries = computed(
	() =>
		loadedItems.value?.map((item) => ({
			...item,
			isNew: isNew(item),
			to: destination(item.path)
		})) ?? []
);
const newCount = computed(() => entries.value.filter((item) => item.isNew).length);
const now = useMinuteClock();
const groups = computed(() => groupByDay(entries.value, now.value));
const list = useTemplateRef('list');
</script>
<template>
	<div class="mx-auto max-w-2xl space-y-4">
		<h1 class="text-headline">{{ m.notifications_title() }}</h1>
		<QueryState :view="view">
			<template #offline
				><EmptyState
					:title="m.notifications_offline_title()"
					:message="m.notifications_offline_message()"
			/></template>
			<EmptyState
				v-if="!entries.length"
				:title="m.notifications_empty_title()"
				:message="m.notifications_empty_message()"
			/>
			<template v-else>
				<div class="flex flex-wrap items-center justify-between">
					<p v-if="newCount" class="hint">{{ m.notifications_new_count({ count: newCount }) }}</p>
					<p v-else-if="!unread" class="hint">{{ m.notifications_all_read() }}</p>
					<button
						v-if="showMarkAll"
						type="button"
						class="quiet"
						:disabled="isPending"
						@click="markAll"
					>
						{{ m.notifications_mark_all_read() }}
					</button>
				</div>
				<div ref="list" class="space-y-5">
					<section v-for="group in groups" :key="group.key" class="space-y-2">
						<h2 class="text-section">{{ group.heading }}</h2>
						<article
							v-for="item in group.items"
							:key="item.id"
							class="panel relative space-y-1 p-4 wrap-anywhere"
						>
							<h3 class="font-semibold">
								<template v-if="item.isNew"
									><span class="mr-2 inline-block size-2.5 rounded-full bg-primary" /><span
										class="sr-only"
										>{{ m.notification_new_label() }}
									</span></template
								>
								<RouterLink
									v-if="item.to"
									:to="item.to"
									class="text-primary after:absolute after:inset-0"
									>{{ item.title }}</RouterLink
								>
								<template v-else>{{ item.title }}</template>
							</h3>
							<p class="whitespace-pre-line">{{ item.body }}</p>
							<time class="hint" :datetime="item.createdAt">{{
								formatRelativeTime(item.createdAt, now)
							}}</time>
						</article>
					</section>
				</div>
				<LoadMoreButton
					v-if="reachable"
					:list="list"
					item-selector="article"
					:has-next-page="!!query.hasNextPage"
					:is-fetching="query.isFetching"
					:is-fetching-next-page="query.isFetchingNextPage"
					:fetch-next-page="() => query.fetchNextPage()"
					:error-message="m.notifications_load_failed()"
				/>
			</template>
		</QueryState>
		<RouterLink class="secondary w-full" to="/profile/notifications">{{
			m.notifications_configure()
		}}</RouterLink>
	</div>
</template>
