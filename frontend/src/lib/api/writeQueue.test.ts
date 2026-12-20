import { MutationObserver, onlineManager, QueryClient } from '@tanstack/svelte-query';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import type { CurrentUserResponse } from '#lib/api/generated/index.js';

import { HttpFailure } from '#lib/api/transport.js';
import { currentUserOptions } from '#lib/services/identity.js';
import { droppedConnectionError } from '#lib/testing/connection.js';

import {
	cancelQueuedSubscribe,
	dropQueuedWrites,
	queuedSubscribeOptions,
	queuedUnsubscribeOptions,
	type QueuedWriteOutcome,
	registerQueuedWrites,
	shouldPersistMutation,
	watchQueuedWrites
} from './writeQueue';

const { deleteSubscription, createSubscription } = vi.hoisted(() => ({
	deleteSubscription: vi.fn(),
	createSubscription: vi.fn()
}));
vi.mock('#lib/api/generated/index.js', async (importOriginal) => ({
	...(await importOriginal<object>()),
	deleteSubscription,
	createSubscription
}));

const SUBSCRIBE = { body: { eventId: 'event-1', leadMinutes: 15 } };

function subscribeObserver(queryClient: QueryClient) {
	return new MutationObserver(queryClient, queuedSubscribeOptions('event-1'));
}

function pendingWrites(queryClient: QueryClient) {
	return queryClient.getMutationCache().findAll({ status: 'pending' });
}

describe('write queue', () => {
	let queryClient: QueryClient;

	beforeEach(() => {
		queryClient = new QueryClient({ defaultOptions: { mutations: { networkMode: 'always' } } });
		queryClient.setQueryData(currentUserOptions().queryKey, { id: 'one' } as CurrentUserResponse);
		registerQueuedWrites(queryClient);
		queryClient.mount();
		createSubscription.mockResolvedValue({ data: { subscriptionId: 'sub-1' } });
	});

	afterEach(() => {
		queryClient.unmount();
		onlineManager.setOnline(true);
		vi.clearAllMocks();
	});

	it('retains a retry in storage and stops it when the session ends', async () => {
		createSubscription.mockRejectedValueOnce(await droppedConnectionError());
		vi.useFakeTimers();
		try {
			const result = subscribeObserver(queryClient)
				.mutate(SUBSCRIBE)
				.catch((error: unknown) => error);
			await vi.advanceTimersByTimeAsync(0);
			const [waiting] = pendingWrites(queryClient);
			expect.soft(waiting && shouldPersistMutation(waiting)).toBe(true);
			dropQueuedWrites(queryClient);
			await vi.advanceTimersByTimeAsync(1000);
			await result;
			expect(createSubscription).toHaveBeenCalledOnce();
		} finally {
			vi.useRealTimers();
		}
	});

	it('drops waiting writes on a direct account switch', async () => {
		onlineManager.setOnline(false);
		void subscribeObserver(queryClient).mutate(SUBSCRIBE);
		await vi.waitFor(() => expect(pendingWrites(queryClient)).toHaveLength(1));
		queryClient.setQueryData(currentUserOptions().queryKey, { id: 'two' } as CurrentUserResponse);
		expect(pendingWrites(queryClient)).toHaveLength(0);
	});

	it('stops after a proxy rejects a write', async () => {
		const failure = new HttpFailure(413);
		createSubscription.mockRejectedValueOnce(failure);
		await expect(subscribeObserver(queryClient).mutate(SUBSCRIBE)).rejects.toBe(failure);
		expect(createSubscription).toHaveBeenCalledTimes(1);
		expect(pendingWrites(queryClient)).toHaveLength(0);
	});

	it('waits offline, is saved, and goes out when the connection returns', async () => {
		onlineManager.setOnline(false);
		void subscribeObserver(queryClient).mutate(SUBSCRIBE);
		await vi.waitFor(() => expect(pendingWrites(queryClient)).toHaveLength(1));

		const [waiting] = pendingWrites(queryClient);
		expect(waiting?.state.isPaused).toBe(true);
		expect(waiting && shouldPersistMutation(waiting)).toBe(true);
		expect(createSubscription).not.toHaveBeenCalled();

		onlineManager.setOnline(true);
		await vi.waitFor(() => expect(pendingWrites(queryClient)).toHaveLength(0));
		expect(createSubscription).toHaveBeenCalledOnce();
	});

	it('pauses a write that got no answer instead of failing it', async () => {
		createSubscription.mockRejectedValueOnce(await droppedConnectionError());
		const sent = subscribeObserver(queryClient).mutate(SUBSCRIBE);
		await vi.waitFor(() => expect(createSubscription).toHaveBeenCalledOnce());
		onlineManager.setOnline(false);

		onlineManager.setOnline(true);
		await expect(sent).resolves.toEqual({ subscriptionId: 'sub-1' });
	});

	it('counts a replayed subscribe the server already has as done', async () => {
		createSubscription.mockRejectedValueOnce({ code: 'SUBSCRIPTION_ALREADY_EXISTS' });

		await expect(subscribeObserver(queryClient).mutate(SUBSCRIBE)).resolves.toBeNull();
	});

	it('cancels a queued subscribe that has not left yet', async () => {
		onlineManager.setOnline(false);
		void subscribeObserver(queryClient).mutate(SUBSCRIBE);
		await vi.waitFor(() => expect(pendingWrites(queryClient)).toHaveLength(1));

		expect(cancelQueuedSubscribe(queryClient, 'other-event')).toBe(false);
		expect(cancelQueuedSubscribe(queryClient, 'event-1')).toBe(true);
		expect(pendingWrites(queryClient)).toHaveLength(0);
	});

	it('reports the outcome of a write that waited, and only that one', async () => {
		const outcomes: QueuedWriteOutcome[] = [];
		const stop = watchQueuedWrites(queryClient, (outcome) => outcomes.push(outcome));

		await subscribeObserver(queryClient).mutate(SUBSCRIBE);
		expect(outcomes).toEqual([]);

		onlineManager.setOnline(false);
		void subscribeObserver(queryClient).mutate(SUBSCRIBE);
		await vi.waitFor(() => expect(pendingWrites(queryClient)).toHaveLength(1));
		onlineManager.setOnline(true);

		await vi.waitFor(() => expect(outcomes).toEqual([{ kind: 'subscribe', ok: true }]));
		stop();
	});

	it("sends one act's unsubscribe and resubscribe in the order they were made", async () => {
		const sent: string[] = [];
		deleteSubscription.mockImplementation(async () => {
			await new Promise((resolve) => setTimeout(resolve, 20));
			sent.push('unsubscribe');
			return { data: undefined };
		});
		createSubscription.mockImplementation(() => {
			sent.push('subscribe');
			return Promise.resolve({ data: { subscriptionId: 'sub-2' } });
		});

		onlineManager.setOnline(false);
		void new MutationObserver(queryClient, queuedUnsubscribeOptions('event-1')).mutate({
			path: { subscriptionId: 'sub-1' }
		});
		void subscribeObserver(queryClient).mutate(SUBSCRIBE);
		await vi.waitFor(() => expect(pendingWrites(queryClient)).toHaveLength(2));

		onlineManager.setOnline(true);
		await vi.waitFor(() => expect(sent).toEqual(['unsubscribe', 'subscribe']));
	});

	it('keeps a subscribe that may have landed instead of cancelling it', async () => {
		createSubscription.mockRejectedValueOnce(await droppedConnectionError());
		vi.useFakeTimers();
		try {
			void subscribeObserver(queryClient).mutate(SUBSCRIBE);
			await vi.advanceTimersByTimeAsync(0);
			expect(createSubscription).toHaveBeenCalledOnce();
			onlineManager.setOnline(false);
			await vi.advanceTimersByTimeAsync(1000);
			expect(pendingWrites(queryClient)[0]?.state.isPaused).toBe(true);

			expect(cancelQueuedSubscribe(queryClient, 'event-1')).toBe(false);
		} finally {
			vi.useRealTimers();
		}
	});
});
