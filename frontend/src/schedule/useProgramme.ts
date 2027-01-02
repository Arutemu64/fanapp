import { useQuery } from '@tanstack/vue-query';
import { storeToRefs } from 'pinia';
import { computed, proxyRefs } from 'vue';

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
	const scheduleQuery = proxyRefs(
		useQuery({ ...getScheduleOptions(), enabled: reachable, networkMode: 'always' })
	);
	const subscriptionsQuery = useQuery({
		...listSubscriptionsOptions(),
		enabled: computed(() => !!user.value)
	});

	const queuedSubscriptions = useQueuedSubscriptionChanges();
	const subscriptions = computed(() =>
		user.value ? (subscriptionsQuery.data.value?.subscriptions ?? []) : []
	);
	const entries = computed<ScheduleEntryWithSubscription[]>(() =>
		mergeSubscriptions(
			scheduleQuery.data?.entries ? scheduleQuery.data : EMPTY_SCHEDULE,
			subscriptions.value,
			queuedSubscriptions.value
		)
	);
	const schedule = computed<ScheduleEventWithSubscription[]>(() => scheduleEvents(entries.value));
	return { scheduleQuery, entries, schedule };
}
