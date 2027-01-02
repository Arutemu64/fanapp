<script setup lang="ts">
import { X } from '@lucide/vue';
import { useQuery } from '@tanstack/vue-query';
import { usePreferredReducedMotion, useTitle } from '@vueuse/core';
import { storeToRefs } from 'pinia';
import { computed, nextTick, shallowRef, useTemplateRef } from 'vue';
import { useRoute, useRouter } from 'vue-router';

import type { ScheduleEventWithSubscription } from '#lib/types/schedule.js';

import { getPublicConfigOptions } from '#lib/api/generated/@tanstack/vue-query.gen.js';
import { useQueryView } from '#lib/composables/useQueryView.js';
import { useSearchInput } from '#lib/composables/useSearchInput.js';
import { m } from '#lib/paraglide/messages.js';
import { trackEvent } from '#lib/services/analytics.js';
import { useSessionStore } from '#lib/stores/session.js';
import { queryGetter } from '#lib/utils/queryParams.js';
import { blockTitleByEventId, secondsUntilActs } from '#lib/utils/scheduleData.js';
import { createSearchIndex } from '#lib/utils/search.js';

import EmptyState from '../components/EmptyState.vue';
import QueryState from '../components/QueryState.vue';
import StaleDataNotice from '../components/StaleDataNotice.vue';
import CurrentEventBar from '../schedule/CurrentEventBar.vue';
import EventCard from '../schedule/EventCard.vue';
import ScheduleBlockSection from '../schedule/ScheduleBlockSection.vue';
import {
	buildScheduleFiltersQuery,
	parseScheduleFilters,
	type ScheduleFilters
} from '../schedule/scheduleFilters';
import { buildScheduleGroups, filterScheduleGroups } from '../schedule/scheduleGrouping';
import ScheduleNotificationsDialog from '../schedule/ScheduleNotificationsDialog.vue';
import ScheduleSkeleton from '../schedule/ScheduleSkeleton.vue';
import ScheduleToolbar from '../schedule/ScheduleToolbar.vue';
import { useProgramme } from '../schedule/useProgramme';

const DEFAULT_CHANGEOVER_SECONDS = 30;

useTitle(m.document_title({ title: m.nav_schedule() }));

const route = useRoute();
const router = useRouter();
const reducedMotion = usePreferredReducedMotion();
const { user } = storeToRefs(useSessionStore());

const showNotificationsDialog = shallowRef(false);
const containerEl = useTemplateRef<HTMLElement>('container');

const { scheduleQuery, entries, schedule } = useProgramme();
const { data: config } = useQuery(getPublicConfigOptions());
const changeoverSeconds = computed(
	() => config.value?.scheduleChangeoverSeconds ?? DEFAULT_CHANGEOVER_SECONDS
);
const secondsAhead = computed(() => secondsUntilActs(schedule.value, changeoverSeconds.value));

const scheduleView = useQueryView(scheduleQuery, m.schedule_load_failed(), 'cached');

const filters = computed(() => parseScheduleFilters(queryGetter(route.query)));
const showOnlySubscribed = computed(() => filters.value.onlySubscribed);

function trackFilterChange(next: ScheduleFilters) {
	if (!filters.value.search && next.search.trim()) {
		trackEvent('schedule-filter', { kind: 'search' });
	}
	if (!filters.value.onlySubscribed && next.onlySubscribed) {
		trackEvent('schedule-filter', { kind: 'mine' });
	}
}

function applyFilters(next: ScheduleFilters) {
	trackFilterChange(next);
	return router.replace(`/schedule${buildScheduleFiltersQuery(next)}`);
}

const {
	search,
	reset: resetSearch,
	cancel
} = useSearchInput(
	() => filters.value.search,
	(term) => {
		void applyFilters({ ...filters.value, search: term });
	}
);

function setScope(value: string) {
	if (value === '') return;
	cancel();
	void applyFilters({ search: search.value, onlySubscribed: value === 'subscribed' });
}

const currentEvent = computed(() => schedule.value.find((event) => event.is_current) ?? null);

const searchIndex = computed(() => {
	const blockTitles = blockTitleByEventId(entries.value);
	return createSearchIndex(schedule.value, (event) => [
		event.number,
		event.title,
		blockTitles.get(event.id),
		event.nominationTitle
	]);
});

const filtered = computed<ScheduleEventWithSubscription[]>(() =>
	searchIndex.value
		.filter(search.value)
		.filter((event) => !showOnlySubscribed.value || event.user_subscription !== null)
);

const isCurrentEventFiltered = computed(
	() =>
		currentEvent.value !== null &&
		!filtered.value.some((event) => event.id === currentEvent.value?.id)
);

const allGroups = computed(() => buildScheduleGroups(entries.value));
const groupedSchedule = computed(() => filterScheduleGroups(allGroups.value, filtered.value));

const resultsSummary = computed(() =>
	filtered.value.length === schedule.value.length
		? m.schedule_total_events({ count: schedule.value.length })
		: m.results_shown_of({ count: filtered.value.length, total: schedule.value.length })
);

const hasActiveFilters = computed(() => showOnlySubscribed.value || search.value.trim().length > 0);

function resetFilters() {
	resetSearch();
	return applyFilters({ search: '', onlySubscribed: false });
}

async function scrollToCurrentEvent() {
	const current = currentEvent.value;
	if (!current) return;
	if (isCurrentEventFiltered.value) {
		await resetFilters();
		await nextTick();
	}
	const row = containerEl.value?.querySelector<HTMLElement>(`[data-event-id="${current.id}"]`);
	row?.scrollIntoView({
		block: 'center',
		behavior: reducedMotion.value === 'reduce' ? 'instant' : 'smooth'
	});
}
</script>

<template>
	<QueryState :view="scheduleView">
		<template #loading>
			<ScheduleSkeleton />
		</template>

		<template #offline>
			<EmptyState :title="m.schedule_offline_title()" :message="m.schedule_offline_message()" />
		</template>

		<template #default="{ stale, cachedAt }">
			<div
				ref="container"
				class="flex grow flex-col gap-4 pb-(--bottom-accessory-clearance) md:pb-0"
			>
				<StaleDataNotice v-if="stale" :message="m.schedule_cached_notice()" :cached-at="cachedAt" />

				<ScheduleToolbar
					v-model:search="search"
					:show-only-subscribed="showOnlySubscribed"
					:results-summary="resultsSummary"
					:has-active-filters="hasActiveFilters"
					:show-notifications="!!user"
					@scope-change="setScope"
					@notifications="showNotificationsDialog = true"
				/>

				<div class="flex flex-col gap-6">
					<template v-if="groupedSchedule.length > 0">
						<template v-for="node in groupedSchedule" :key="node.key">
							<div
								v-if="node.kind === 'interlude'"
								:data-event-id="node.event.id"
								class="scroll-mt-28 overflow-clip rounded-xl border border-dashed border-border bg-muted/40"
							>
								<EventCard
									:event="node.event"
									:current-event="currentEvent"
									:user="user"
									:seconds-ahead="secondsAhead.get(node.event.id) ?? null"
									variant="interlude"
								/>
							</div>

							<ScheduleBlockSection v-else v-slot="{ event }" :block="node">
								<div :data-event-id="event.id" class="scroll-mt-28">
									<EventCard
										:event="event"
										:current-event="currentEvent"
										:user="user"
										:seconds-ahead="secondsAhead.get(event.id) ?? null"
									/>
								</div>
							</ScheduleBlockSection>
						</template>
					</template>

					<EmptyState
						v-else-if="hasActiveFilters"
						:title="m.common_nothing_found()"
						:message="m.schedule_try_other_filters()"
					>
						<button type="button" class="secondary min-h-10 px-3 text-sm" @click="resetFilters">
							<X class="size-4" aria-hidden="true" />
							{{ m.schedule_reset_filters() }}
						</button>
					</EmptyState>

					<EmptyState
						v-else
						:title="m.schedule_empty_title()"
						:message="m.schedule_empty_message()"
					/>
				</div>

				<CurrentEventBar v-if="currentEvent" :event="currentEvent" @jump="scrollToCurrentEvent" />
			</div>
		</template>
	</QueryState>

	<ScheduleNotificationsDialog
		v-if="user && showNotificationsDialog"
		v-model:open="showNotificationsDialog"
		:user="user"
	/>
</template>
