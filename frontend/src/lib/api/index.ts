import {
	CancelledError,
	type QueryCacheNotifyEvent,
	type QueryClient,
	type QueryExecuteOptions,
	type QueryKey
} from '@tanstack/svelte-query';

import type { ResolvedRequestOptions } from '#lib/api/generated/client/index.js';

import { getApiErrorCode, gotNoApiAnswer } from '#lib/api/errors.js';
import { getCurrentUserQueryKey } from '#lib/api/generated/@tanstack/svelte-query.gen.js';
import { client } from '#lib/api/generated/client.gen.js';
import { HttpFailure, isConnectionFailure } from '#lib/api/transport.js';
import { markReachable, probeReachability } from '#lib/services/reachability.js';
import { FIRST_PAINT_TIMEOUT_MS } from '#lib/utils/fetchTimeout.js';

export function queryForLoad<TData, TError, TQueryKey extends QueryKey>(
	queryClient: QueryClient,
	options: QueryExecuteOptions<TData, TError, TData, TData, TQueryKey>
): Promise<TData> {
	let timer: ReturnType<typeof setTimeout> | undefined;
	const budget = new Promise<never>((_, reject) => {
		timer = setTimeout(
			() => reject(new DOMException('signal timed out', 'TimeoutError')),
			FIRST_PAINT_TIMEOUT_MS
		);
	});
	const query = queryClient.query({ ...options, retry: false, networkMode: 'always' });
	return Promise.race([query, budget]).finally(() => clearTimeout(timer));
}

const IDENTITY_PATH = '/me';
const CREDENTIAL_CHECK_PATHS = new Set(['/auth/login', '/auth/login-with-code']);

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

// Install before the first load. Restored writes can run before the layout mounts.
function handleRequestError(error: unknown, response?: Response): unknown {
	const interrupted = isConnectionFailure(error);
	if (!response || response.ok) {
		if (interrupted) void probeReachability();
		return error;
	}
	// A dropped error body still leaves the HTTP status. Preserve unrelated errors and aborts.
	if (error instanceof Error && !interrupted) return error;

	const failure = getApiErrorCode(error) ? error : new HttpFailure(response.status);
	markReachable(!gotNoApiAnswer(failure));
	return failure;
}

const errorId = client.interceptors.error.use(handleRequestError);
if (import.meta.hot) {
	import.meta.hot.dispose(() => client.interceptors.error.eject(errorId));
}

export function watchApiResponses(
	queryClient: QueryClient,
	onSessionExpired: () => void
): () => void {
	const responseId = client.interceptors.response.use(
		(response: Response, _request: Request, options: ResolvedRequestOptions) => {
			if (response.ok) markReachable(true);

			if (response.status !== 401) return response;
			if (CREDENTIAL_CHECK_PATHS.has(options.url)) return response;
			if (options.url === IDENTITY_PATH) {
				onSessionExpired();
			} else {
				void queryClient.refetchQueries(
					{ queryKey: getCurrentUserQueryKey() },
					{ cancelRefetch: false }
				);
			}
			return response;
		}
	);

	return () => client.interceptors.response.eject(responseId);
}
