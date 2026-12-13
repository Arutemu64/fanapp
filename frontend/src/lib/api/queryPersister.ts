import type { PersistedClient, Persister } from '@tanstack/svelte-query-persist-client';

import * as Sentry from '@sentry/sveltekit';
import { del, get, set } from 'idb-keyval';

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
