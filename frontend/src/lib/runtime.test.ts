import { afterEach, expect, test, vi } from 'vitest';

import { canReloadForChunk, isChunkLoadError, readSettings } from './runtime';

afterEach(() => {
	vi.unstubAllGlobals();
});

test('development and static previews start without server settings', () => {
	expect(readSettings()).toBeUndefined();
	expect(readSettings('__FANFAN_CLIENT__')).toBeUndefined();
});
test('reads public settings injected by the host at runtime', () => {
	const settings = {
		siteUrl: 'https://example.test',
		sentry: { dsn: '', environment: 'preview', tracesSampleRate: 0 },
		umami: { websiteId: 'site', scriptUrl: '/stats.js' }
	};
	expect(readSettings(JSON.stringify(settings))).toEqual(settings);
});

test('recognizes browser chunk and CSS preload failures', () => {
	expect(
		isChunkLoadError(new TypeError('Failed to fetch dynamically imported module: /_app/a.js'))
	).toBe(true);
	expect(isChunkLoadError(new TypeError('Importing a module script failed.'))).toBe(true);
	expect(isChunkLoadError(new Error('Unable to preload CSS for /_app/a.css'))).toBe(true);
	expect(isChunkLoadError(new Error('Unexpected render failure'))).toBe(false);
});

test('throttles chunk recovery reloads to once per 30s while online', () => {
	const store = new Map<string, string>();
	vi.stubGlobal('navigator', { onLine: true });
	vi.stubGlobal('sessionStorage', {
		getItem: (key: string) => store.get(key) ?? null,
		setItem: (key: string, value: string) => {
			store.set(key, value);
		}
	});

	expect(canReloadForChunk(40_000)).toBe(true);
	expect(canReloadForChunk(50_000)).toBe(false);
	expect(canReloadForChunk(70_001)).toBe(true);

	vi.stubGlobal('navigator', { onLine: false });
	expect(canReloadForChunk(120_000)).toBe(false);
});
