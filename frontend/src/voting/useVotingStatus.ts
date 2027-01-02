import { useQuery } from '@tanstack/vue-query';
import { useTimeoutFn } from '@vueuse/core';
import { storeToRefs } from 'pinia';
import { computed, shallowRef, watch } from 'vue';

import { getVotingStatusOptions } from '#lib/api/generated/@tanstack/vue-query.gen.js';
import { useSessionStore } from '#lib/stores/session.js';
import { hasVotingEnded } from '#lib/utils/votingStatus.js';

export function useVotingStatus() {
	const { reachable } = storeToRefs(useSessionStore());
	const query = useQuery(getVotingStatusOptions());
	const delay = shallowRef(0);
	const now = shallowRef(Date.now());
	const timer = useTimeoutFn(
		() => {
			now.value = Date.now();
			void query.refetch();
		},
		delay,
		{ immediate: false }
	);
	watch(
		[query.data, now, reachable],
		([data, time, online]) => {
			timer.stop();
			if (!data || !online) return;
			const bounds = [data.votingStartsAt, data.votingEndsAt];
			const next = bounds
				.map((value) => Date.parse(value ?? ''))
				.filter((ms) => ms > time)
				.sort((a, b) => a - b)[0];
			if (next === undefined) return;
			delay.value = Math.min(Math.max(0, next - Date.now()), 2_147_483_647);
			timer.start();
		},
		{ immediate: true }
	);
	const status = computed(() =>
		reachable.value && !query.isError.value ? query.data.value : undefined
	);
	const canVote = computed(
		() => !!status.value?.canVote && !hasVotingEnded(status.value.votingEndsAt, now.value)
	);
	return { status, canVote };
}
