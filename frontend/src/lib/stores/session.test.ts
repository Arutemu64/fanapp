import { QueryClient, VueQueryPlugin } from '@tanstack/vue-query';
import { createPinia, disposePinia, storeToRefs } from 'pinia';
import { expect, it, onTestFinished } from 'vitest';
import { createApp } from 'vue';
import { createMemoryHistory, createRouter } from 'vue-router';

import type { CurrentUserResponse } from '#lib/api/generated/index.js';

import { currentUserOptions } from '#lib/services/identity.js';

import { useSessionStore } from './session';
import { useTabMemoryStore } from './tabMemory';

const identity = currentUserOptions().queryKey;

function createClient(id: string) {
	const pinia = createPinia();
	const queryClient = new QueryClient();
	queryClient.setQueryData(identity, { id } as CurrentUserResponse);
	const router = createRouter({
		history: createMemoryHistory(),
		routes: [
			{ path: '/map', meta: { tab: '/map' }, component: {} },
			{ path: '/schedule', meta: { tab: '/schedule' }, component: {} },
			{ path: '/:pathMatch(.*)*', component: {} }
		]
	});
	createApp({}).use(pinia).use(VueQueryPlugin, { queryClient }).use(router);
	onTestFinished(() => {
		disposePinia(pinia);
		queryClient.clear();
	});
	return {
		queryClient,
		router,
		session: useSessionStore(pinia),
		tabs: useTabMemoryStore(pinia)
	};
}

it('keeps restored identity and navigation separate for each app', async () => {
	const first = createClient('one');
	const second = createClient('two');
	await first.router.push('/map?floor=2');
	expect(first.tabs.tabHref('/map')).toBe('/map?floor=2');
	expect(second.tabs.tabHref('/map')).toBe('/map');
	first.session.clear();
	expect(first.session.user).toBeNull();
	expect(first.tabs.tabHref('/map')).toBe('/map');
	expect(second.session.user?.id).toBe('two');
});

it('preserves links on profile refresh and clears them immediately on account switch', async () => {
	const { queryClient, router, session, tabs } = createClient('one');
	const { user } = storeToRefs(session);
	const { headerBack } = storeToRefs(tabs);
	await router.push('/schedule?mine=1');
	await router.push('/notifications');
	queryClient.setQueryData(identity, { id: 'one', username: 'updated' } as CurrentUserResponse);
	expect(user.value?.username).toBe('updated');
	expect(headerBack.value?.to).toBe('/schedule?mine=1');
	expect(tabs.tabHref('/schedule')).toBe('/schedule?mine=1');

	queryClient.setQueryData(identity, { id: 'two' } as CurrentUserResponse);
	expect(user.value?.id).toBe('two');
	expect(headerBack.value?.to).toBe('/');
	expect(tabs.tabHref('/schedule')).toBe('/schedule');
});

it('stops reacting to identity and route changes after store disposal', async () => {
	const { queryClient, router, session, tabs } = createClient('one');
	tabs.$dispose();
	session.$dispose();
	queryClient.setQueryData(identity, null);
	await router.push('/map?floor=2');
	expect(session.user?.id).toBe('one');
	expect(tabs.tabHref('/map')).toBe('/map');
});
