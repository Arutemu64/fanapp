import { defineStore } from 'pinia';
import { computed, onScopeDispose, shallowReactive, shallowRef, watch } from 'vue';
import {
	type RouteLocationNormalized,
	type RouteLocationNormalizedLoaded,
	useRouter
} from 'vue-router';

import { m } from '#lib/paraglide/messages.js';

import { useSessionStore } from './session';

interface BackLink {
	to: string;
	label: string;
}

export const useTabMemoryStore = defineStore('tabMemory', () => {
	const router = useRouter();
	const session = useSessionStore();
	const lastSearches = shallowReactive<Record<string, string>>({});
	const scrollPositions = new Map<string, number>();
	// Each history entry keeps its original bell destination, even after Back and Forward.
	const origins = new Map<number, string>();
	const history = router.options.history;
	let traversing = false;
	onScopeDispose(
		history.listen(() => {
			traversing = true;
		})
	);
	const notificationOrigin = shallowRef<string | null>(null);

	function $reset() {
		for (const key of Object.keys(lastSearches)) Reflect.deleteProperty(lastSearches, key);
		scrollPositions.clear();
		origins.clear();
		notificationOrigin.value = null;
	}
	watch(() => session.user?.id, $reset, { flush: 'sync' });

	function rememberOrigin(from: string | null, restore: boolean) {
		const position = history.state.position;
		if (typeof position !== 'number') return from;
		if (restore) return origins.get(position) ?? null;
		if (from) origins.set(position, from);
		else origins.delete(position);
		return from;
	}
	function rememberTab(to: RouteLocationNormalized, from: RouteLocationNormalized) {
		if (from.meta.tab === from.path && from.path !== to.path) {
			scrollPositions.set(from.path, globalThis.scrollY);
		}
		if (to.meta.tab === to.path) {
			if (lastSearches[to.path] === to.fullPath) {
				to.meta.tabScrollTop = scrollPositions.get(to.path) ?? 0;
			}
			lastSearches[to.path] = to.fullPath;
		}
	}
	const stop = router.afterEach((to, from, failure) => {
		const restore = traversing;
		traversing = false;
		if (failure) return;
		rememberTab(to, from);
		if (to.path !== '/notifications') return;
		const fromBell = session.user && isBellOrigin(from);
		notificationOrigin.value = rememberOrigin(fromBell ? from.fullPath : null, restore);
	});
	onScopeDispose(stop);

	function tabHref(path: string): string {
		return lastSearches[path] ?? path;
	}

	const headerBack = computed(() =>
		backLink(router.currentRoute.value, notificationOrigin.value, tabHref)
	);
	return { lastSearches, notificationOrigin, tabHref, headerBack, $reset };
});

function isBellOrigin(from: RouteLocationNormalized) {
	return from.matched.length > 0 && from.path !== '/login' && from.path !== '/notifications';
}

function backLink(
	{ path, meta }: RouteLocationNormalizedLoaded,
	origin: string | null,
	tabHref: (path: string) => string
): BackLink | null {
	if (meta.tab === path) return null;
	if (path === '/notifications' && origin) {
		return { to: origin, label: m.common_back() };
	}
	if (path.startsWith('/tools/users/')) return { to: '/tools/users', label: m.users_back() };
	if (path.startsWith('/tools/')) return { to: '/tools', label: m.tools_back() };
	if (meta.tab === '/profile') return { to: tabHref('/profile'), label: m.profile_back() };
	if (meta.tab === '/schedule') {
		return { to: tabHref('/schedule'), label: m.schedule_back() };
	}
	if (meta.tab === '/voting') {
		return { to: tabHref('/voting'), label: m.voting_back_to_nominations() };
	}
	return { to: tabHref('/'), label: m.common_to_home() };
}
