import { storeToRefs } from 'pinia';
import { computed, type MaybeRef, toValue } from 'vue';

import { useSessionStore } from '#lib/stores/session.js';
import { type QueryPolicy, type QuerySnapshot, queryView } from '#lib/utils/queryView.js';

type ReactiveQuerySnapshot<T> = {
	[K in keyof QuerySnapshot<T>]: K extends 'refetch'
		? QuerySnapshot<T>[K]
		: MaybeRef<QuerySnapshot<T>[K]>;
};

export function useQueryView<T>(
	query: ReactiveQuerySnapshot<T>,
	errorMessage: string,
	policy: QueryPolicy = 'live'
) {
	const { reachable } = storeToRefs(useSessionStore());
	return computed(() =>
		queryView(
			{
				data: toValue(query.data),
				error: toValue(query.error),
				isError: toValue(query.isError),
				isRefetchError: toValue(query.isRefetchError),
				fetchStatus: toValue(query.fetchStatus),
				failureReason: toValue(query.failureReason),
				dataUpdatedAt: toValue(query.dataUpdatedAt),
				refetch: query.refetch
			},
			{ policy, reachable: reachable.value, errorMessage }
		)
	);
}
