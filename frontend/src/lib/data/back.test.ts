import { describe, expect, it } from 'vitest';

import { resolvePath } from '#lib/utils/paths.js';

import { headerBack, parentTarget } from './back';
import { TAB_ROOTS } from './nav';

const pages = Object.keys(import.meta.glob('/src/routes/**/+page.svelte'))
	.filter((file) => file.startsWith('/src/routes/(app)/'))
	.map(
		(file) =>
			file
				.replace('/src/routes', '')
				.replaceAll(/\/\([^/]+\)/g, '')
				.replace('/+page.svelte', '') || '/'
	);

describe('header navigation', () => {
	it.each(pages)('has a finite path to a tab from %s', (page) => {
		const visited = new Set<string>();
		let path = page;
		while (!TAB_ROOTS.has(path)) {
			expect(visited.has(path)).toBe(false);
			visited.add(path);
			const parent = parentTarget(path);
			expect(parent?.label).toBeTruthy();
			if (!parent) throw new Error(`Missing parent for ${path}`);
			path = resolvePath(parent.href);
			expect(pages).toContain(path);
		}
		expect(parentTarget(path)).toBeUndefined();
	});

	it.each([
		['/feedback', 'profile'],
		['/tools', 'profile'],
		['/tools/users', 'tools'],
		['/tools/users/42', 'tools/users'],
		['/notifications', ''],
		['/guide/info', ''],
		['/profile/notifications', 'profile'],
		['/voting/42', 'voting']
	])('links %s to %s', (path, parent) => {
		expect(parentTarget(path)?.href).toBe(parent);
	});

	it('preserves the notification origin including query and hash', () => {
		const origin = new URL('https://example.org/schedule?q=test#item');
		expect(headerBack('/notifications', {}, origin)?.href).toBe(origin.href);
		expect(headerBack('/feedback', {}, origin)?.href).toBe('/profile');
	});
});
