import type { Page } from '@playwright/test';

import { config } from './data';
export async function guestApi(page: Page) {
	await page.route('**/api/**', (route) => route.fulfill({ json: {} }));
	await page.route('**/api/events', (route) => route.fulfill({ status: 204 }));
	await page.route('**/api/schedule', (r) =>
		r.fulfill({ json: { entries: [], currentEventId: null } })
	);
	await page.route('**/api/schedule/subscriptions', (r) =>
		r.fulfill({ json: { subscriptions: [] } })
	);
	await page.route('**/api/debug/health', (route) =>
		route.fulfill({ json: { status: 'healthy' } })
	);
	await page.route('**/api/me', (route) =>
		route.fulfill({ status: 401, json: { code: 'UNAUTHORIZED' } })
	);
	await page.route('**/api/config', (route) => route.fulfill({ json: config }));
}

export async function readSavedCache(page: Page): Promise<string> {
	return page.evaluate(async () => {
		const db = await new Promise<IDBDatabase>((resolve, reject) => {
			const request = indexedDB.open('fanfan-vue');
			request.onsuccess = () => resolve(request.result);
			request.onerror = () => reject(request.error ?? new Error('IndexedDB open failed'));
		});
		const req = db.transaction('queries').objectStore('queries').get('fanfan-vue-query-cache');
		return new Promise<string>((resolve) => {
			req.onsuccess = () => {
				db.close();
				resolve(req.result === undefined ? '' : JSON.stringify(req.result));
			};
		});
	});
}
