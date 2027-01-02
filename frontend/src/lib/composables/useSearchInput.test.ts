// @vitest-environment jsdom

import { describe, expect, it, onTestFinished, vi } from 'vitest';
import { createApp, h, shallowRef } from 'vue';
import { createMemoryHistory, createRouter, RouterView } from 'vue-router';

import { useSearchInput } from './useSearchInput';

async function mountSearchRoute(initial = '') {
	const external = shallowRef(initial);
	const writes: string[] = [];
	let search!: ReturnType<typeof useSearchInput>['search'];

	const SearchRoute = {
		setup() {
			search = useSearchInput(
				() => external.value,
				(next) => {
					external.value = next;
					writes.push(next);
				}
			).search;
			return () => h('div');
		}
	};

	const router = createRouter({
		history: createMemoryHistory(),
		routes: [
			{ path: '/search', component: SearchRoute },
			{ path: '/other', component: { render: () => h('div') } }
		]
	});
	await router.push('/search');
	await router.isReady();

	const root = document.createElement('div');
	const app = createApp({ render: () => h(RouterView) });
	app.use(router);
	app.mount(root);
	onTestFinished(() => app.unmount());

	return { external, router, search, writes };
}

describe('useSearchInput', () => {
	it('debounces writes, syncs external changes when idle, and cancels on clear or popstate', async () => {
		vi.useFakeTimers();
		onTestFinished(() => {
			vi.useRealTimers();
		});

		const { external, search, writes } = await mountSearchRoute('anime');
		expect(search.value).toBe('anime');

		search.value = 'cosplay';

		// External update while a debounced write is pending does not clobber typed text.
		external.value = 'stale';
		await vi.advanceTimersByTimeAsync(100);
		expect(search.value).toBe('cosplay');

		// Popstate cancels the pending debounce before 300ms elapses.
		window.dispatchEvent(new Event('popstate'));
		await vi.advanceTimersByTimeAsync(300);
		expect(writes).toEqual([]);

		// Clear cancels any pending commit and writes empty immediately.
		search.value = 'fair';

		search.value = '';
		await vi.advanceTimersByTimeAsync(300);
		expect(search.value).toBe('');
		expect(writes).toEqual(['']);
	});

	it('cancels a pending debounced write when leaving the route', async () => {
		vi.useFakeTimers();
		onTestFinished(() => {
			vi.useRealTimers();
		});

		const { router, search, writes } = await mountSearchRoute();
		search.value = 'quest';

		await router.push('/other');
		await vi.advanceTimersByTimeAsync(300);
		expect(writes).toEqual([]);
	});
});
