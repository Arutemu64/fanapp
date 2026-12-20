import * as Sentry from '@sentry/sveltekit';
import { MutationCache, QueryCache, QueryClient } from '@tanstack/svelte-query';
import { persistQueryClient } from '@tanstack/svelte-query-persist-client';

import type { PublicConfigResponse } from '#lib/api/generated/types.gen.js';

import { getDeployment } from '#lib/api/deployment.js';
import { gotNoApiAnswer, isUnexpectedRequestError } from '#lib/api/errors.js';
import { getPublicConfigQueryKey } from '#lib/api/generated/@tanstack/svelte-query.gen.js';
import {
	CACHE_MAX_AGE_MS,
	isOfflineQuery,
	OFFLINE_QUERY_KEYS,
	QUERY_CACHE_BUSTER
} from '#lib/api/offlineQueries.js';
import { createIdbPersister } from '#lib/api/queryPersister.js';
import {
	dropQueuedWrites,
	registerQueuedWrites,
	shouldPersistMutation
} from '#lib/api/writeQueue.js';
import {
	currentUserOptions,
	isLogoutPending,
	settleIdentityForBoot
} from '#lib/services/identity.js';
import { setEventTimeZone } from '#lib/utils/eventZone.svelte.js';

import type { LayoutLoad } from './$types';

export const ssr = false;

function reportUnexpectedRequestError(error: unknown) {
	if (isUnexpectedRequestError(error)) {
		Sentry.captureException(error, { tags: { source: 'tanstack-query' } });
	}
}

export const load: LayoutLoad = async () => {
	const queryClient = new QueryClient({
		queryCache: new QueryCache({ onError: reportUnexpectedRequestError }),
		mutationCache: new MutationCache({ onError: reportUnexpectedRequestError }),
		defaultOptions: {
			queries: {
				staleTime: 60 * 1000,
				retry: (failureCount, error) => failureCount < 3 && gotNoApiAnswer(error)
			},
			mutations: {
				networkMode: 'always'
			}
		}
	});
	for (const queryKey of OFFLINE_QUERY_KEYS) {
		queryClient.setQueryDefaults(queryKey, { gcTime: CACHE_MAX_AGE_MS });
	}
	registerQueuedWrites(queryClient);

	const persister = createIdbPersister();
	const [, restored] = persistQueryClient({
		queryClient,
		persister,
		maxAge: CACHE_MAX_AGE_MS,
		buster: QUERY_CACHE_BUSTER,
		dehydrateOptions: {
			shouldDehydrateQuery: (query) =>
				isOfflineQuery(query.queryKey) && query.state.data !== undefined,
			shouldDehydrateMutation: shouldPersistMutation
		}
	});
	await restored;
	setEventTimeZone(
		getDeployment(queryClient.getQueryData<PublicConfigResponse>(getPublicConfigQueryKey()))
			?.timezone
	);

	if (isLogoutPending() || !queryClient.getQueryData(currentUserOptions().queryKey)) {
		dropQueuedWrites(queryClient);
	}
	const identityReady = settleIdentityForBoot(queryClient);
	return { queryClient, identityReady, flushCache: persister.flush };
};
