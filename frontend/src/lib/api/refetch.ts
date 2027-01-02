import { CancelledError, type QueryCacheNotifyEvent, type QueryClient } from '@tanstack/vue-query';

import { getApiErrorCode, gotNoApiAnswer } from './errors';
const SESSION_ERROR_CODES = new Set(['AUTHENTICATION_ERROR', 'USER_NOT_AUTHENTICATED']);

function isQuietRefetchFailure(query: QueryCacheNotifyEvent['query'], error: unknown): boolean {
	if (query.state.data === undefined || query.getObserversCount() === 0) return true;
	if (query.state.fetchMeta?.fetchMore) return true;
	if (query.meta?.quietRefetchErrors === true) return true;
	if (gotNoApiAnswer(error) || error instanceof CancelledError) return true;
	return SESSION_ERROR_CODES.has(getApiErrorCode(error) ?? '');
}

export function watchBackgroundRefetchErrors(
	queryClient: QueryClient,
	onFailure: () => void
): () => void {
	return queryClient.getQueryCache().subscribe((event) => {
		if (event.type !== 'updated' || event.action.type !== 'error') return;

		const error: unknown = event.action.error;
		if (isQuietRefetchFailure(event.query, error)) return;

		onFailure();
	});
}
