import { storeToRefs } from 'pinia';
import { computed } from 'vue';

import { useSessionStore } from '#lib/stores/session.js';
import { type QueryPolicy, type QuerySnapshot, queryView } from '#lib/utils/queryView.js';

export function useQueryView<T>(
	query: QuerySnapshot<T>,
	errorMessage: string,
	policy: QueryPolicy = 'live'
) {
	const { reachable } = storeToRefs(useSessionStore());
	return computed(() => queryView(query, { policy, reachable: reachable.value, errorMessage }));
}
