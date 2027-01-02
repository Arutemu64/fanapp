import type { PersistedClient } from '@tanstack/query-persist-client-core';
import type { FetchStatus } from '@tanstack/vue-query';

import * as Sentry from '@sentry/vue';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { createIdbPersister, QUERY_CACHE_KEY } from './queryPersister';

const { store, set } = vi.hoisted(() => {
	const entries = new Map<string, unknown>();
	return {
		store: entries,
		set: vi.fn((key: string, value: unknown) => {
			entries.set(key, structuredClone(value));
			return Promise.resolve();
		})
	};
});
vi.mock('idb-keyval', () => ({
	createStore: () => undefined,
	set,
	get: (key: string) => Promise.resolve(structuredClone(store.get(key))),
	del: (key: string) => Promise.resolve(store.delete(key))
}));
vi.mock('@sentry/vue', () => ({ captureException: vi.fn() }));

function client(
	timestamp: number,
	error: Error | null = null,
	fetchStatus: FetchStatus = 'idle'
): PersistedClient {
	return {
		timestamp,
		buster: '',
		clientState: {
			mutations: [],
			queries: [
				{
					queryKey: [{ _id: 'getSchedule' }],
					queryHash: 'getSchedule',
					dehydratedAt: timestamp,
					state: {
						data: { events: [] },
						dataUpdateCount: 1,
						dataUpdatedAt: timestamp,
						error,
						errorUpdateCount: error ? 1 : 0,
						errorUpdatedAt: error ? timestamp : 0,
						fetchFailureCount: 0,
						fetchFailureReason: null,
						fetchMeta: null,
						isInvalidated: false,
						status: error ? 'error' : 'success',
						fetchStatus
					}
				}
			]
		}
	};
}

describe('createIdbPersister', () => {
	beforeEach(() => {
		vi.useFakeTimers();
	});

	afterEach(() => {
		vi.unstubAllGlobals();
		vi.useRealTimers();
		vi.clearAllMocks();
		store.clear();
	});

	it('does not undo a removal when a delayed save fires', async () => {
		const persister = createIdbPersister();
		await persister.persistClient(client(1));
		await persister.removeClient();
		vi.advanceTimersByTime(1000);
		expect(await persister.restoreClient()).toBeUndefined();
	});

	it('saves account cleanup without waiting for the query timer', async () => {
		const persister = createIdbPersister();
		const signedIn = client(1);
		const [identity] = signedIn.clientState.queries;
		if (!identity) throw new Error('Missing fixture');
		identity.queryKey = [{ _id: 'getCurrentUser' }];
		identity.state.data = { id: 'one' };
		await persister.persistClient(signedIn);
		persister.flush();
		const guest = structuredClone(signedIn);
		const [user] = guest.clientState.queries;
		if (!user) throw new Error('Missing fixture');
		user.state.data = null;
		await persister.persistClient(guest);
		expect(await persister.restoreClient()).toEqual(guest);
	});

	it('flushes a pending query snapshot immediately', async () => {
		const persister = createIdbPersister();
		await persister.persistClient(client(1));
		persister.flush();
		expect(await persister.restoreClient()).toEqual(client(1));
		vi.advanceTimersByTime(1000);
		expect(set).toHaveBeenCalledOnce();
	});

	it('saves an active write immediately and restores it paused', async () => {
		const persister = createIdbPersister();
		const snapshot = client(1);
		snapshot.clientState.mutations.push({
			mutationKey: ['submitFeedback'],
			state: {
				context: undefined,
				data: undefined,
				error: null,
				failureCount: 0,
				failureReason: null,
				isPaused: false,
				status: 'pending',
				variables: { body: { text: 'test' } },
				submittedAt: 1
			}
		});
		await persister.persistClient(snapshot);
		const restored = await persister.restoreClient();
		expect(restored?.clientState.mutations[0]?.state.isPaused).toBe(true);
		expect(snapshot.clientState.mutations[0]?.state.isPaused).toBe(false);
		await persister.persistClient(client(2));
		expect(await persister.restoreClient()).toEqual(client(2));
	});

	it('writes a burst of saves once, with the latest client', async () => {
		const persister = createIdbPersister();

		await persister.persistClient(client(1));
		vi.advanceTimersByTime(750);
		await persister.persistClient(client(2));
		expect(set).not.toHaveBeenCalled();

		vi.advanceTimersByTime(250);
		expect(set).toHaveBeenCalledExactlyOnceWith(QUERY_CACHE_KEY, client(2), undefined);
	});

	it('writes again for a save after the last write', async () => {
		const persister = createIdbPersister();

		await persister.persistClient(client(1));
		vi.advanceTimersByTime(1000);
		await persister.persistClient(client(2));
		vi.advanceTimersByTime(1000);

		expect(set).toHaveBeenCalledTimes(2);
		expect(set).toHaveBeenLastCalledWith(QUERY_CACHE_KEY, client(2), undefined);
	});

	it('skips a save that would write what is already on disk', async () => {
		const persister = createIdbPersister();

		await persister.persistClient(client(1));
		vi.advanceTimersByTime(1000);
		await persister.persistClient(client(1, null, 'fetching'));
		vi.advanceTimersByTime(1000);

		expect(set).toHaveBeenCalledOnce();
	});

	it('writes again after a failed write, though nothing changed since', async () => {
		set.mockRejectedValueOnce(new DOMException('quota', 'QuotaExceededError'));
		const persister = createIdbPersister();

		await persister.persistClient(client(1));
		await vi.advanceTimersByTimeAsync(1000);
		await persister.persistClient(client(1));
		await vi.advanceTimersByTimeAsync(1000);

		expect(set).toHaveBeenCalledTimes(2);
	});

	it('restores a saved query error as an Error', async () => {
		const persister = createIdbPersister();

		await persister.persistClient(client(1, new Error('Failed to fetch')));
		vi.advanceTimersByTime(1000);
		const restored = await persister.restoreClient();

		const error = restored?.clientState.queries[0]?.state.error;
		expect(error).toBeInstanceOf(Error);
		expect(error).toHaveProperty('message', 'Failed to fetch');
	});

	it('reports a write that fails', async () => {
		const failure = new DOMException('could not be cloned', 'DataCloneError');
		set.mockRejectedValueOnce(failure);
		const persister = createIdbPersister();

		await persister.persistClient(client(1));
		await vi.advanceTimersByTimeAsync(1000);

		expect(Sentry.captureException).toHaveBeenCalledExactlyOnceWith(failure, {
			tags: { source: 'query-persister' }
		});
	});
});
