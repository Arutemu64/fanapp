import type { PersistedClient, Persister } from '@tanstack/svelte-query-persist-client';

import * as Sentry from '@sentry/sveltekit';
import { hashKey } from '@tanstack/svelte-query';
import { del, get, set } from 'idb-keyval';

import { API_BASE_URL } from '#lib/constants/api.js';

export const QUERY_CACHE_KEY = 'fanfan-query-cache';

const SAVE_INTERVAL_MS = 1000;

function fingerprint({ buster, clientState }: PersistedClient) {
	const queries = clientState.queries.map(({ queryHash, state }) => [
		queryHash,
		state.dataUpdatedAt,
		state.errorUpdatedAt,
		state.isInvalidated
	]);
	const mutations = clientState.mutations.map(({ mutationKey, state }) => [
		mutationKey,
		state.submittedAt,
		state.isPaused,
		state.failureCount
	]);
	return {
		queries: JSON.stringify([buster, queries]),
		count: queries.length,
		queue: JSON.stringify(mutations),
		guest: clientState.queries.some(({ state }) => state.data === null)
	};
}

const EMPTY = { queries: '', count: 0, queue: '[]', guest: false };

function isLegacyApiKey(params: unknown): params is { baseUrl: string } {
	if (typeof params !== 'object' || params === null || !('baseUrl' in params)) return false;
	if (typeof params.baseUrl !== 'string' || params.baseUrl === API_BASE_URL) return false;
	try {
		const url = new URL(params.baseUrl);
		return url.href.replace(/\/$/, '') === location.origin + API_BASE_URL;
	} catch {
		return false;
	}
}

// Generated query keys include the API base. Restore the owner before boot checks the queue.
function migrateApiBase(client: PersistedClient) {
	for (const query of client.clientState.queries) {
		const [params, ...rest] = query.queryKey;
		if (!isLegacyApiKey(params)) continue;
		query.queryKey = [{ ...params, baseUrl: API_BASE_URL }, ...rest];
		query.queryHash = hashKey(query.queryKey);
	}
}

function prepareReplay(client: PersistedClient) {
	for (const { state } of client.clientState.mutations) {
		if (state.isPaused) continue;
		// An interrupted subscribe may already have reached the server.
		state.failureCount = Math.max(1, state.failureCount);
		state.isPaused = true;
	}
}

export function createIdbPersister(): Persister & { flush: () => void } {
	let latest: PersistedClient | undefined;
	let previous = EMPTY;
	let saveTimer: ReturnType<typeof setTimeout> | undefined;

	function flush() {
		if (!latest) return;
		clearTimeout(saveTimer);
		saveTimer = undefined;
		const written = previous;
		set(QUERY_CACHE_KEY, latest).catch((error: unknown) => {
			Sentry.captureException(error, { tags: { source: 'query-persister' } });
			if (previous === written) previous = EMPTY;
		});
		latest = undefined;
	}

	return {
		flush,
		persistClient(client) {
			const next = fingerprint(client);
			const queueChanged = next.queue !== previous.queue;
			if (!queueChanged && next.queries === previous.queries && next.guest === previous.guest)
				return;
			const cleanup = next.count < previous.count || (next.guest && !previous.guest);
			latest = client;
			previous = next;
			if (queueChanged || cleanup) flush();
			else saveTimer ??= setTimeout(flush, SAVE_INTERVAL_MS);
		},
		async restoreClient() {
			const saved = await get<PersistedClient>(QUERY_CACHE_KEY);
			if (saved) {
				previous = fingerprint(saved);
				migrateApiBase(saved);
				prepareReplay(saved);
			}
			return saved;
		},
		removeClient: () => {
			clearTimeout(saveTimer);
			saveTimer = undefined;
			latest = undefined;
			previous = EMPTY;
			return del(QUERY_CACHE_KEY);
		}
	};
}
