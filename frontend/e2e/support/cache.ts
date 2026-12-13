import type { Page } from '@playwright/test';

export function savedCache(page: Page) {
	return page.evaluate(
		() =>
			new Promise<string>((resolve, reject) => {
				const open = indexedDB.open('keyval-store');
				open.onerror = () => reject(new Error('Opening saved cache failed', { cause: open.error }));
				open.onsuccess = () => {
					const db = open.result;
					if (!db.objectStoreNames.contains('keyval')) {
						db.close();
						resolve('');
						return;
					}
					const read = db.transaction('keyval').objectStore('keyval').get('fanfan-query-cache');
					read.onsuccess = () => resolve(JSON.stringify(read.result ?? ''));
					read.onerror = () =>
						reject(new Error('Reading saved cache failed', { cause: read.error }));
					db.close();
				};
			})
	);
}
