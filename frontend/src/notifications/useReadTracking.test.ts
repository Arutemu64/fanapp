import { QueryClient, VueQueryPlugin } from '@tanstack/vue-query';
import { createPinia, disposePinia } from 'pinia';
import { describe, expect, it, onTestFinished, vi } from 'vitest';
import { computed, createApp, effectScope, shallowRef } from 'vue';
import { createMemoryHistory, createRouter } from 'vue-router';

import type { CurrentUserResponse, NotificationResponse } from '#lib/api/generated/index.js';

import { countUnreadNotificationsQueryKey } from '#lib/api/generated/@tanstack/vue-query.gen.js';
import { currentUserOptions } from '#lib/services/identity.js';
import { useSessionStore } from '#lib/stores/session.js';

import { useReadTracking } from './useReadTracking';

vi.mock('#lib/constants/api.js', () => ({ API_BASE_URL: 'https://venue.test/api' }));

function makeNote(id: string, seenAt: string | null = null): NotificationResponse {
	return {
		id,
		title: `Note ${id}`,
		body: 'Body',
		type: 'schedule_change',
		path: null,
		seenAt,
		createdAt: '2027-04-01T10:00:00Z',
		mailingId: null
	};
}

function setupReadTracking(
	items: ReturnType<typeof shallowRef<NotificationResponse[] | undefined>>,
	{ initialUnread = 0, online = true } = {}
) {
	vi.stubGlobal('navigator', { onLine: online });
	const pinia = createPinia();
	const queryClient = new QueryClient({
		defaultOptions: {
			mutations: { networkMode: 'always' },
			queries: { networkMode: 'always', retry: false, staleTime: Infinity }
		}
	});
	queryClient.setQueryData(currentUserOptions().queryKey, { id: 'u1' } as CurrentUserResponse);
	queryClient.setQueryData(countUnreadNotificationsQueryKey(), { count: initialUnread });
	const router = createRouter({
		history: createMemoryHistory(),
		routes: [{ path: '/:pathMatch(.*)*', component: {} }]
	});
	const app = createApp({}).use(pinia).use(VueQueryPlugin, { queryClient }).use(router);
	const session = useSessionStore(pinia);
	const scope = effectScope();
	const tracking = scope.run(() => app.runWithContext(() => useReadTracking(items)));
	if (!tracking) throw new Error('Failed to start effect scope');
	onTestFinished(() => {
		scope.stop();
		disposePinia(pinia);
		queryClient.clear();
	});
	return { queryClient, session, tracking };
}

describe('useReadTracking', () => {
	it('settles opening state on an empty feed so mark-all is shown when off-page unread items exist', async () => {
		const fetchMock = vi.fn();
		vi.stubGlobal('fetch', fetchMock);
		const items = shallowRef<NotificationResponse[] | undefined>(undefined);
		const { tracking } = setupReadTracking(items, { initialUnread: 3 });

		expect(tracking.showMarkAll.value).toBe(false);

		items.value = [];
		await vi.waitFor(() => expect(tracking.showMarkAll.value).toBe(true));
		expect(fetchMock).not.toHaveBeenCalled();
	});

	it('waits until online to mark items read and keeps arrived items highlighted after seenAt refresh', async () => {
		const markedBatches: string[][] = [];
		vi.stubGlobal('fetch', async (input: string | Request) => {
			const req = input instanceof Request ? input : new Request(input);
			if (req.url.endsWith('/notifications/mark-read')) {
				const body = (await req.json()) as { notificationIds: string[] };
				markedBatches.push(body.notificationIds);
				return new Response(null, { status: 204 });
			}
			if (req.url.endsWith('/notifications/unread-count')) {
				return Response.json({ count: 0 });
			}
			return new Response(null, { status: 204 });
		});

		const items = shallowRef<NotificationResponse[] | undefined>([makeNote('n1', null)]);
		const { session, tracking } = setupReadTracking(items, { initialUnread: 1, online: false });

		const newCount = computed(() => (items.value ?? []).filter(tracking.isNew).length);
		expect(newCount.value).toBe(1);
		expect(markedBatches).toEqual([]);

		// Reconnect without replacing items first: unseen set records 'n1' and sends batch.
		session.reachable = true;
		await vi.waitFor(() => expect(markedBatches).toEqual([['n1']]));

		// Server later returns 'n1' with seenAt populated; it stays highlighted for this visit.
		items.value = [makeNote('n1', '2027-04-01T10:05:00Z')];
		expect(newCount.value).toBe(1);
	});

	it('releases failed batch IDs for retry and clears unread count on markAll', async () => {
		let serverUnread = 2;
		let failNextMarkRead = true;
		const markedBatches: string[][] = [];
		vi.stubGlobal('fetch', async (input: string | Request) => {
			const req = input instanceof Request ? input : new Request(input);
			if (req.url.endsWith('/notifications/mark-read')) {
				const body = (await req.json()) as { notificationIds: string[] };
				markedBatches.push(body.notificationIds);
				if (failNextMarkRead) {
					failNextMarkRead = false;
					return new Response(null, { status: 500 });
				}
				return new Response(null, { status: 204 });
			}
			if (req.url.endsWith('/notifications/mark-all-read')) {
				serverUnread = 0;
				return new Response(null, { status: 204 });
			}
			if (req.url.endsWith('/notifications/unread-count')) {
				return Response.json({ count: serverUnread });
			}
			return new Response(null, { status: 204 });
		});

		const items = shallowRef<NotificationResponse[] | undefined>([makeNote('n1', null)]);
		const { tracking } = setupReadTracking(items, { initialUnread: 2 });

		await vi.waitFor(() => expect(markedBatches).toEqual([['n1']]));
		await vi.waitFor(() => expect(tracking.showMarkAll.value).toBe(true));

		// Next feed update retries failed 'n1' alongside newly loaded 'n2'.
		items.value = [makeNote('n1', null), makeNote('n2', null)];
		await vi.waitFor(() => expect(markedBatches).toEqual([['n1'], ['n1', 'n2']]));

		tracking.markAll();
		await vi.waitFor(() => expect(tracking.unread.value).toBe(0));
		expect(tracking.showMarkAll.value).toBe(false);
	});
});
