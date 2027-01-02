import type { QueryClient } from '@tanstack/vue-query';

import { getUserQueryKey, listUsersQueryKey } from '#lib/api/generated/@tanstack/vue-query.gen.js';

export function refreshUser(client: QueryClient, userId: string) {
	return Promise.all([
		client.invalidateQueries({ queryKey: getUserQueryKey({ path: { userId } }) }),
		client.invalidateQueries({ queryKey: listUsersQueryKey() })
	]);
}
