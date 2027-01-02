import { useQuery } from '@tanstack/vue-query';
import { storeToRefs } from 'pinia';
import { computed } from 'vue';

import type {
	ScheduleEntryWithSubscription,
	ScheduleEventWithSubscription
} from '#lib/types/schedule.js';

import {
	getScheduleOptions,
	listSubscriptionsOptions
} from '#lib/api/generated/@tanstack/vue-query.gen.js';
import { useQueuedSubscriptionChanges } from '#lib/api/useQueuedWrite.js';
import { useSessionStore } from '#lib/stores/session.js';
import { EMPTY_SCHEDULE, mergeSubscriptions, scheduleEvents } from '#lib/utils/scheduleData.js';

export function useProgramme() {
	const { user, reachable } = storeToRefs(useSessionStore());
	const scheduleQuery = useQuery(() => ({
		...getScheduleOptions(),
		enabled: reachable.value,
		networkMode: 'always' as const
	}));
	const subscriptionsQuery = useQuery(() => ({
		...listSubscriptionsOptions(),
		enabled: !!user.value
	}));

	const queuedSubscriptions = useQueuedSubscriptionChanges();
	const subscriptions = computed(() =>
		user.value ? (subscriptionsQuery.data.value?.subscriptions ?? []) : []
	);
	const entries = computed<ScheduleEntryWithSubscription[]>(() =>
		mergeSubscriptions(
			scheduleQuery.data.value?.entries ? scheduleQuery.data.value : EMPTY_SCHEDULE,
			subscriptions.value,
			queuedSubscriptions.value
		)
	);
	const schedule = computed<ScheduleEventWithSubscription[]>(() => scheduleEvents(entries.value));
	return { scheduleQuery, entries, schedule };
}
