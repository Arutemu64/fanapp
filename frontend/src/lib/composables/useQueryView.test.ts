import { onlineManager, QueryClient, VueQueryPlugin } from '@tanstack/vue-query';
import { createPinia, disposePinia } from 'pinia';
import { describe, expect, it, onTestFinished, vi } from 'vitest';
import { createApp, effectScope, shallowRef } from 'vue';
import { createMemoryHistory, createRouter } from 'vue-router';

import { useSessionStore } from '#lib/stores/session.js';

import { useQueryView } from './useQueryView';

describe('useQueryView', () => {
	it('unwraps Ref query fields without proxyRefs and reacts to data and reachability', () => {
		vi.stubGlobal('navigator', { onLine: true });
		const pinia = createPinia();
		const queryClient = new QueryClient();
		const router = createRouter({
			history: createMemoryHistory(),
			routes: [{ path: '/', component: {} }]
		});
		const app = createApp({}).use(pinia).use(VueQueryPlugin, { queryClient }).use(router);
		const session = useSessionStore(pinia);
		const scope = effectScope();

		onTestFinished(() => {
			scope.stop();
			disposePinia(pinia);
			queryClient.clear();
			onlineManager.setOnline(true);
		});

		const data = shallowRef<string | undefined>(undefined);
		const fetchStatus = shallowRef<'fetching' | 'paused' | 'idle'>('fetching');

		const view = app.runWithContext(() =>
			scope.run(() =>
				useQueryView(
					{
						data,
						error: shallowRef(null),
						isError: shallowRef(false),
						isRefetchError: shallowRef(false),
						fetchStatus,
						failureReason: shallowRef(null),
						dataUpdatedAt: shallowRef(100),
						refetch: vi.fn(() => Promise.resolve())
					},
					'Load failed',
					'cached'
				)
			)
		);
		if (!view) throw new Error('Expected active scope');

		expect(view.value.kind).toBe('loading');

		data.value = 'programme';
		fetchStatus.value = 'idle';
		expect(view.value).toEqual({
			kind: 'ready',
			data: 'programme',
			stale: false,
			cachedAt: 100
		});

		session.offline();
		expect(view.value).toMatchObject({ kind: 'ready', data: 'programme', stale: true });
	});
});
