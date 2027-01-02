<script setup lang="ts">
import { useInfiniteQuery } from '@tanstack/vue-query';
import { useTitle } from '@vueuse/core';
import { storeToRefs } from 'pinia';
import { computed, proxyRefs, useTemplateRef } from 'vue';
import { RouterLink } from 'vue-router';

import type { ListScheduleChangesResponse } from '#lib/api/generated/index.js';

import { listScheduleChangesInfiniteOptions } from '#lib/api/generated/@tanstack/vue-query.gen.js';
import { pagination } from '#lib/api/pagination.js';
import { useQueryView } from '#lib/composables/useQueryView.js';
import { m } from '#lib/paraglide/messages.js';
import { useSessionStore } from '#lib/stores/session.js';
import { canManageSchedule } from '#lib/utils/permissions.js';

import EmptyState from '../components/EmptyState.vue';
import LoadMoreButton from '../components/LoadMoreButton.vue';
import QueryState from '../components/QueryState.vue';
import ScheduleChangeCard from '../schedule/ScheduleChangeCard.vue';

const SCHEDULE_CHANGES_PAGE_SIZE = 20;

useTitle(m.document_title({ title: m.schedule_changes_title() }));

const { user } = storeToRefs(useSessionStore());
const authorized = computed(() => canManageSchedule(user.value));

const rawQuery = useInfiniteQuery({
	...listScheduleChangesInfiniteOptions({
		query: { limit: SCHEDULE_CHANGES_PAGE_SIZE }
	}),
	enabled: authorized,
	...pagination<ListScheduleChangesResponse>()
});
const changesQuery = proxyRefs(rawQuery);

const changes = computed(
	() => changesQuery.data?.pages.flatMap((page) => page.scheduleChanges) ?? []
);
const changesView = useQueryView(changesQuery, m.schedule_changes_load_failed(), 'cached');

const listEl = useTemplateRef('list');
</script>

<template>
	<div
		v-if="!authorized"
		class="mx-auto max-w-md rounded-2xl border bg-card p-6 text-center"
		role="alert"
	>
		<h1 class="text-section">{{ m.error_title_forbidden() }}</h1>
		<p class="mt-2 text-muted-foreground">{{ m.schedule_changes_forbidden() }}</p>
		<RouterLink
			to="/"
			class="mt-4 inline-flex min-h-11 items-center rounded-full bg-primary px-5 text-primary-foreground"
		>
			{{ m.common_to_home() }}
		</RouterLink>
	</div>

	<div v-else class="mx-auto max-w-3xl space-y-4">
		<h1 class="text-headline">{{ m.schedule_changes_title() }}</h1>

		<QueryState :view="changesView">
			<EmptyState v-if="changes.length === 0" :message="m.schedule_changes_empty()" />
			<template v-else>
				<div ref="list" class="flex flex-col gap-3">
					<ScheduleChangeCard v-for="change in changes" :key="change.id" :change="change" />
				</div>

				<LoadMoreButton
					:has-next-page="!!rawQuery.hasNextPage.value"
					:is-fetching="rawQuery.isFetching.value"
					:is-fetching-next-page="rawQuery.isFetchingNextPage.value"
					:fetch-next-page="() => rawQuery.fetchNextPage()"
					:list="listEl"
					:error-message="m.schedule_changes_load_failed()"
				/>
			</template>
		</QueryState>
	</div>
</template>
