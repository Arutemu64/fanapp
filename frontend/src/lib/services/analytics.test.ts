import { describe, expect, it, onTestFinished, vi } from 'vitest';
import { createMemoryHistory, createRouter } from 'vue-router';

import {
	trackEvent,
	trackPageView,
	umamiScriptAttributes,
	watchPopstatePageViews
} from './analytics';

const config = {
	scriptUrl: 'https://stats.example.com/script.js',
	websiteId: 'b6f1c2d4-0000-4000-8000-000000000000',
	siteUrl: 'https://app.example.com'
};

describe('umamiScriptAttributes', () => {
	it('returns null without a script URL or website ID', () => {
		expect(umamiScriptAttributes({ ...config, scriptUrl: '' })).toBeNull();
		expect(umamiScriptAttributes({ ...config, websiteId: '' })).toBeNull();
	});

	it('limits tracking to the site host and drops query and hash', () => {
		expect(umamiScriptAttributes(config)).toEqual({
			src: config.scriptUrl,
			'data-website-id': config.websiteId,
			'data-do-not-track': 'true',
			'data-exclude-search': 'true',
			'data-exclude-hash': 'true',
			'data-domains': 'app.example.com'
		});
	});

	it('skips the domain filter when the site URL does not parse', () => {
		expect(umamiScriptAttributes({ ...config, siteUrl: '' })).not.toHaveProperty('data-domains');
	});
});

describe('trackEvent', () => {
	it('does nothing before the tracker loads', () => {
		expect(() => trackEvent('logout')).not.toThrow();
	});

	it('forwards the event and its data to Umami', () => {
		const track = vi.fn();
		vi.stubGlobal('umami', { track });

		trackEvent('login', { method: 'code' });

		expect(track).toHaveBeenCalledWith('login', { method: 'code' });
	});
});

describe('trackPageView', () => {
	it('sends the new URL without its query and hash', () => {
		const track = vi.fn();
		vi.stubGlobal('umami', { track });

		trackPageView(new URL('https://app.example.com/schedule?day=2#now'));

		const [buildPayload] = track.mock.calls[0] as [(defaults: object) => object];
		expect(buildPayload({ website: 'id', url: 'https://app.example.com/map' })).toEqual({
			website: 'id',
			url: 'https://app.example.com/schedule'
		});
	});
});

describe('watchPopstatePageViews', () => {
	it('tracks Back and Forward across paths while skipping push, same-path query pops and redirects', async () => {
		const track = vi.fn();
		vi.stubGlobal('umami', { track });
		vi.stubGlobal('location', new URL('https://app.example.com'));

		let locked = false;
		const router = createRouter({
			history: createMemoryHistory(),
			routes: [
				{ path: '/', component: {} },
				{ path: '/map', component: {} },
				{ path: '/schedule', component: {} },
				{ path: '/account', meta: { protected: true }, component: {} },
				{ path: '/login', component: {} }
			]
		});
		router.beforeEach((to) => {
			if (locked && to.meta.protected) return '/login';
		});

		const stop = watchPopstatePageViews(router);
		onTestFinished(stop);

		await router.push('/');
		await router.push('/map?floor=1');
		await router.push('/map?floor=2');
		await router.push('/schedule?mine=1#top');
		await router.push('/account');
		expect(track).not.toHaveBeenCalled();

		// Back from /account to /schedule?mine=1#top -> tracks /schedule
		router.back();
		await vi.waitFor(() => expect(track).toHaveBeenCalledTimes(1));
		const [firstPayload] = track.mock.calls[0] as [(defaults: object) => object];
		expect(firstPayload({})).toEqual({ url: 'https://app.example.com/schedule' });

		// Back from /schedule to /map?floor=2 -> tracks /map
		router.back();
		await vi.waitFor(() => expect(track).toHaveBeenCalledTimes(2));

		// Back from /map?floor=2 to /map?floor=1 -> same pathname, skipped
		router.back();
		await vi.waitFor(() => expect(router.currentRoute.value.fullPath).toBe('/map?floor=1'));
		expect(track).toHaveBeenCalledTimes(2);

		// Forward twice to /schedule, then Forward to /account while locked -> redirected to /login (push/replace handles it)
		router.forward();
		await vi.waitFor(() => expect(router.currentRoute.value.fullPath).toBe('/map?floor=2'));
		router.forward();
		await vi.waitFor(() => expect(track).toHaveBeenCalledTimes(3));

		locked = true;
		router.forward();
		await vi.waitFor(() => expect(router.currentRoute.value.fullPath).toBe('/login'));
		expect(track).toHaveBeenCalledTimes(3);
	});
});
