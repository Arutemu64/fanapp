import { useQuery } from '@tanstack/vue-query';
import { useDocumentVisibility, useIntervalFn, useTimestamp } from '@vueuse/core';
import { computed, proxyRefs, readonly, watch, watchEffect } from 'vue';

import { validateFestivalDates } from '#lib/api/festivalDates.js';
import { getPublicConfigOptions } from '#lib/api/generated/@tanstack/vue-query.gen.js';
import { useQueryView } from '#lib/composables/useQueryView.js';
import { m } from '#lib/paraglide/messages.js';

import { getFestivalPhase } from './festivalPhase';

export function useFestival() {
	const query = proxyRefs(
		useQuery({
			...getPublicConfigOptions({ responseValidator: validateFestivalDates }),
			retryOnMount: false,
			retry: false
		})
	);
	const view = useQueryView(query, m.home_config_error(), 'cached');
	const {
		timestamp: now,
		resume,
		pause
	} = useTimestamp({
		controls: true,
		scheduler: (cb) => useIntervalFn(cb, 1000, { immediate: false, immediateCallback: true })
	});
	const phase = computed(() => {
		const config = query.data;
		if (!config) return undefined;
		return getFestivalPhase(
			now.value,
			Date.parse(config.festivalStartsAt),
			Date.parse(config.festivalEndsAt)
		);
	});
	const visibility = useDocumentVisibility();
	watchEffect(() => {
		if (visibility.value === 'visible' && phase.value && phase.value !== 'after') resume();
		else pause();
	});
	watch(phase, (next, previous) => {
		if (previous && next) void query.refetch();
	});
	return { now: readonly(now), phase, view, retry: () => query.refetch() };
}
