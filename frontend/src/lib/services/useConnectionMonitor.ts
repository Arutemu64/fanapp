import { useQueryClient } from '@tanstack/vue-query';
import {
	useDocumentVisibility,
	useIntervalFn,
	useLocalStorage,
	useOnline,
	whenever
} from '@vueuse/core';
import { storeToRefs } from 'pinia';
import { shallowRef, watch } from 'vue';

import { warmOfflineCache } from '#lib/api/offlineQueries.js';
import { useSessionStore } from '#lib/stores/session.js';

import { pendingKey } from './identity';

const MIN_POLL_MS = 3000;
const MAX_POLL_MS = 30000;

export function useConnectionMonitor() {
	const session = useSessionStore();
	const { reachable, user } = storeToRefs(session);
	const { offline, reconnect, clear } = session;
	const online = useOnline();
	const visible = useDocumentVisibility();
	const queries = useQueryClient();
	const delay = shallowRef(MIN_POLL_MS);
	const poll = useIntervalFn(
		() => {
			void reconnect().then(() => {
				if (!reachable.value) delay.value = Math.min(delay.value * 2, MAX_POLL_MS);
			});
		},
		delay,
		{ immediate: false }
	);
	watch(
		reachable,
		(ok) => {
			if (ok) poll.pause();
			else {
				delay.value = MIN_POLL_MS;
				poll.resume();
			}
		},
		{ immediate: true }
	);
	watch(online, (ok) => (ok ? reconnect() : offline()));
	watch(visible, (state) => {
		if (state === 'visible') void reconnect();
	});
	whenever(
		() => user.value?.id,
		() => {
			void warmOfflineCache(queries);
		}
	);
	const pendingLogout = useLocalStorage(pendingKey, '', { writeDefaults: false });
	watch(pendingLogout, (pending) => {
		if (pending) clear();
		else void reconnect();
	});
}
