import { storeToRefs } from 'pinia';
import { computed } from 'vue';
import { toast } from 'vue-sonner';

import { m } from '#lib/paraglide/messages.js';
import { useSessionStore } from '#lib/stores/session.js';

export function useOfflineWriteGate() {
	const { reachable } = storeToRefs(useSessionStore());
	const blocked = computed(() => !reachable.value);

	function guard<A extends unknown[]>(action: (...args: A) => unknown): (...args: A) => void {
		return (...args) => {
			if (reachable.value) {
				void action(...args);
				return;
			}
			const [first] = args;
			if (first instanceof Event) first.preventDefault();
			toast.info(m.offline_action_hint());
		};
	}

	return { blocked, guard };
}
