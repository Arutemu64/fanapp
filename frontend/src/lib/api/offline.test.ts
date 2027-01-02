import type { PersistedClient } from '@tanstack/query-persist-client-core';

import { MutationObserver, onlineManager, QueryClient } from '@tanstack/vue-query';
import { afterEach, expect, it, vi } from 'vitest';

import { createConnection } from '#lib/services/connection.js';
import { currentUserOptions } from '#lib/services/identity.js';

import type { CurrentUserResponse } from './generated';

import { restoreOffline } from './offline';
import { queuedFeedbackOptions } from './writeQueue';

vi.mock('#lib/constants/api.js', () => ({ API_BASE_URL: 'https://venue.test/api' }));
afterEach(() => onlineManager.setOnline(true));

async function savedQueue() {
	let saved: PersistedClient | undefined;
	const storage = {
		persistClient: (snapshot: PersistedClient) => {
			saved = structuredClone(snapshot);
		},
		restoreClient: () => saved,
		removeClient: () => {
			saved = undefined;
		},
		flush: () => {}
	};
	const client = new QueryClient();
	const cache = await restoreOffline(client, storage);
	client.setQueryData(currentUserOptions().queryKey, { id: 'owner' } as CurrentUserResponse);
	client.setQueryData([{ _id: 'getSettings' }], { secret: true });
	void new MutationObserver(client, queuedFeedbackOptions()).mutate({
		body: { text: 'Привет', feedbackId: '01945678-2222-7000-8000-111111111111' }
	});
	await vi.waitFor(() => expect(saved?.clientState.mutations).toHaveLength(1));
	cache.dispose();
	return storage;
}

it('restores only allowed reads and replays once with the expected owner', async () => {
	const storage = await savedQueue();
	const writes: Request[] = [];
	vi.stubGlobal('navigator', { onLine: true });
	vi.stubGlobal('fetch', (input: string | Request) => {
		if (input === '/api/debug/health') return Promise.resolve(Response.json({ status: 'healthy' }));
		if (input instanceof Request && input.method === 'POST') writes.push(input);
		return Promise.resolve(new Response(null, { status: 204 }));
	});
	const client = new QueryClient();
	const cache = await restoreOffline(client, storage);
	client.mount();
	expect(client.getQueryData([{ _id: 'getSettings' }])).toBeUndefined();
	const logout = Promise.withResolvers<boolean>();
	const identity = Promise.withResolvers<undefined>();
	const refresh = vi.fn(() => identity.promise);
	const settleLogout = vi.fn(() => logout.promise);
	const connection = createConnection(client, refresh, settleLogout);
	const startup = connection.reconnect(true);
	await vi.waitFor(() => expect(settleLogout).toHaveBeenCalledOnce());
	expect(refresh).not.toHaveBeenCalled();
	expect(writes).toHaveLength(0);
	logout.resolve(true);
	await vi.waitFor(() => expect(refresh).toHaveBeenCalledOnce());
	expect(writes).toHaveLength(0);
	identity.resolve(undefined);
	await startup;
	await vi.waitFor(() => expect(writes).toHaveLength(1));
	const [request] = writes;
	if (!request) throw new Error('Expected captured write');
	expect(request.headers.get('X-Expected-User-Id')).toBe('owner');
	expect(await request.json()).toMatchObject({ text: 'Привет' });
	await vi.waitFor(() => expect(storage.restoreClient()?.clientState.mutations).toHaveLength(0));
	cache.dispose();
	client.unmount();
});
it.each(['logout', 'owner missing', 'owner changed'])(
	'discards a restored queue on %s',
	async (reason) => {
		const storage = await savedQueue();
		if (reason === 'logout') vi.stubGlobal('localStorage', { getItem: () => '1' });
		if (reason === 'owner missing') {
			const restored = storage.restoreClient();
			if (restored) restored.clientState.queries = [];
		}
		const client = new QueryClient();
		const cache = await restoreOffline(client, storage);
		if (reason === 'owner changed')
			client.setQueryData(currentUserOptions().queryKey, { id: 'other' } as CurrentUserResponse);
		expect(client.getMutationCache().getAll()).toHaveLength(0);
		cache.dispose();
	}
);
