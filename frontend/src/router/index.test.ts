import { afterEach, describe, expect, it, vi } from 'vitest';
import { createMemoryHistory } from 'vue-router';

import type { CurrentUserResponse } from '#lib/api/generated/index.js';
import type { useSessionStore } from '#lib/stores/session.js';

import { toolFor } from '#lib/data/tools.js';

import { createAppRouter } from './index';

afterEach(() => {
	vi.unstubAllGlobals();
	vi.restoreAllMocks();
});

// These tests exercise route decisions. Playwright loads the actual page chunks.
vi.mock('../pages/LoginPage.vue', () => ({ default: {} }));
vi.mock('../pages/HomePage.vue', () => ({ default: {} }));
vi.mock('../pages/SchedulePage.vue', () => ({ default: {} }));
vi.mock('../tools/ToolsLayout.vue', () => ({ default: {} }));
vi.mock('../tools/ToolsHub.vue', () => ({ default: {} }));
vi.mock('../tools/quest/QuestTool.vue', () => ({ default: {} }));

type SessionStore = ReturnType<typeof useSessionStore>;

function stubSession(user: CurrentUserResponse | null, reachable = true): SessionStore {
	return { user, reachable } as SessionStore;
}

describe('createAppRouter', () => {
	it('gives every page exactly one title owner', () => {
		const router = createAppRouter(Promise.resolve(stubSession(null)), createMemoryHistory());

		const errors: string[] = [];
		for (const { path, meta, children, redirect } of router.getRoutes()) {
			if (redirect !== undefined || children.some((child) => child.path === '')) continue;

			const toolTitle = toolFor(meta.tool)?.title().trim();
			if (meta.tool && !toolTitle) errors.push(`${path} has no title for tool ${meta.tool}`);

			const navbarTitle =
				typeof meta.headerTitle === 'function'
					? meta.headerTitle()
					: (meta.headerTitle ?? toolTitle);
			if (meta.titlePlacement === 'content') {
				if (navbarTitle !== undefined) errors.push(`${path} declares two title owners`);
			} else if (!navbarTitle?.trim()) {
				errors.push(`${path} needs a navbar title or titlePlacement: 'content'`);
			}
		}
		expect(errors).toEqual([]);
	});

	it('redirects guests from protected routes to login with the full return path', async () => {
		const router = createAppRouter(Promise.resolve(stubSession(null)), createMemoryHistory());

		await router.push('/profile/account?from=qr');

		expect(router.currentRoute.value.name).toBe('login');
		expect(router.currentRoute.value.query).toEqual({ next: '/profile/account?from=qr' });
	});

	it('redirects signed-in users away from login to a sanitized target', async () => {
		vi.stubGlobal('location', new URL('https://app.example.com'));
		const user = { id: 'u1' } as CurrentUserResponse;
		const router = createAppRouter(Promise.resolve(stubSession(user)), createMemoryHistory());

		await router.push('/login?next=/schedule?mine=1');
		expect(router.currentRoute.value.fullPath).toBe('/schedule?mine=1');

		await router.push('/login?next=//evil.example');
		expect(router.currentRoute.value.fullPath).toBe('/');
	});

	it('redirects offline-unavailable staff tools to /tools while allowing offline quest tool', async () => {
		const user = { id: 'staff-1', role: 'organizer', permissions: ['*'] } as CurrentUserResponse;
		const router = createAppRouter(
			Promise.resolve(stubSession(user, false)),
			createMemoryHistory()
		);

		await router.push('/tools/users');
		expect(router.currentRoute.value.fullPath).toBe('/tools');

		await router.push('/tools/quest');
		expect(router.currentRoute.value.fullPath).toBe('/tools/quest');
	});

	it('reloads directly to the requested destination once when a lazy route chunk fails', async () => {
		const assign = vi.fn();
		const store = new Map<string, string>();
		vi.stubGlobal('location', { assign });
		vi.stubGlobal('navigator', { onLine: true });
		vi.stubGlobal('sessionStorage', {
			getItem: (key: string) => store.get(key) ?? null,
			setItem: (key: string, value: string) => {
				store.set(key, value);
			}
		});
		const errorSpy = vi.spyOn(console, 'error').mockImplementation(() => {});
		const router = createAppRouter(Promise.resolve(stubSession(null)), createMemoryHistory());
		router.addRoute({
			path: '/stale-chunk',
			component: () =>
				Promise.reject(new TypeError('Failed to fetch dynamically imported module: /_app/chunk.js'))
		});

		await expect(router.push('/stale-chunk?tab=1')).rejects.toThrow(/dynamically imported module/);
		expect(assign).toHaveBeenCalledTimes(1);
		expect(assign).toHaveBeenCalledWith('/stale-chunk?tab=1');
		expect(errorSpy).not.toHaveBeenCalled();
	});
});
