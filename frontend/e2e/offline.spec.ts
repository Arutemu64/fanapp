import { guestApi } from './api';
import { expect, test } from './browser';
import { config, visitor } from './data';

test('offline logout survives restart and revokes before reading the old cookie', async ({
	page
}) => {
	let reachable = true;
	let signedIn = true;
	const requests: string[] = [];
	await guestApi(page);
	await page.route('**/api/debug/health', (route) =>
		reachable ? route.fulfill({ json: { status: 'healthy' } }) : route.abort()
	);
	await page.route('**/api/me', (route) => {
		requests.push('me');
		return signedIn ? route.fulfill({ json: visitor }) : route.fulfill({ status: 401 });
	});
	await page.route('**/api/auth/logout', (route) => {
		requests.push('logout');
		signedIn = false;
		return route.fulfill({ status: 204 });
	});
	await page.goto('/profile');
	await expect(page.getByRole('link', { name: /Anya/ })).toBeVisible();
	reachable = false;
	await page.evaluate(() => window.dispatchEvent(new Event('offline')));
	await expect(page.getByText('Нет интернета')).toBeVisible();
	await page.getByRole('button', { name: 'Выйти' }).click();
	await page.getByRole('dialog').getByRole('button', { name: 'Выйти' }).click();
	await expect(page).toHaveURL('/');
	await page.goto('/profile');
	await expect(page.getByRole('link', { name: /Войти/ })).toBeVisible();
	expect(requests).toEqual(['me']);
	reachable = true;
	await expect.poll(() => requests, { timeout: 10000 }).toEqual(['me', 'logout', 'me']);
	await expect(page.getByText(/Anya/)).toHaveCount(0);
});

test.describe('production shell', () => {
	test.use({ serviceWorkers: 'allow' });

	test('installed worker opens a guide and cached profile offline then refreshes on reconnect', async ({
		page,
		context
	}) => {
		// WebKit cannot reliably intercept requests from a controlled document with page.route.
		await page.addInitScript(
			({ visitor, config }) => {
				const fetch = window.fetch.bind(window);
				window.fetch = async (input, init) => {
					const path = new URL(
						input instanceof Request ? input.url : input.toString(),
						location.href
					).pathname;
					if (!path.startsWith('/api/')) return fetch(input, init);
					if (!navigator.onLine) throw new TypeError('Offline');
					if (path === '/api/debug/health') return Response.json({ status: 'healthy' });
					if (path === '/api/config') return Response.json(config);
					if (path === '/api/me')
						return Response.json({
							...visitor,
							username: sessionStorage.getItem('test-name') ?? visitor.username
						});
					return Response.json({});
				};
			},
			{ visitor, config }
		);
		await page.goto('/profile');
		await expect(page.getByRole('link', { name: /Anya/ })).toBeVisible();
		await page.waitForFunction(() => navigator.serviceWorker.controller !== null);
		await expect
			.poll(() =>
				page.evaluate(async () => {
					const db = await new Promise<IDBDatabase>((resolve, reject) => {
						const request = indexedDB.open('fanfan-vue');
						request.onsuccess = () => resolve(request.result);
						request.onerror = () => reject(request.error ?? new Error('IndexedDB open failed'));
					});
					const req = db
						.transaction('queries')
						.objectStore('queries')
						.get('fanfan-vue-query-cache');
					return new Promise<string>((resolve) => {
						req.onsuccess = () => {
							db.close();
							resolve(req.result === undefined ? '' : JSON.stringify(req.result));
						};
					});
				})
			)
			.toContain('Anya');
		await page.evaluate(() => sessionStorage.setItem('test-name', 'Nika'));
		await context.setOffline(true);
		await page.goto('/guide/fair');
		await page.reload();
		await expect(page.getByRole('article')).toContainText('Почти 500');
		await page.getByRole('link', { name: 'Профиль' }).click();
		await expect(page.getByRole('link', { name: /Anya/ })).toBeVisible();
		await context.setOffline(false);
		await expect(page.getByRole('link', { name: /Nika/ })).toBeVisible({ timeout: 10000 });
		const cached = await page.evaluate(async () =>
			Promise.all(
				(await caches.keys()).map(async (key) =>
					(await (await caches.open(key)).keys()).map((req) => new URL(req.url).pathname)
				)
			)
		);
		expect(cached.flat()).toContain('/200.html');
		expect(cached.flat().some((p) => p.startsWith('/api/'))).toBe(false);
	});
});

test('a captive portal triggers recovery even without a browser offline event', async ({
	page
}) => {
	await guestApi(page);
	let online = true;
	await page.route('**/api/debug/health', (r) =>
		online
			? r.fulfill({ json: { status: 'healthy' } })
			: r.fulfill({ contentType: 'text/html', body: '<html></html>' })
	);
	await page.route('**/api/me', (r) => r.fulfill({ json: visitor }));
	await page.route('**/api/me/username-suggestion', (r) => r.abort());
	await page.goto('/profile/account');
	await page.getByRole('button', { name: 'Редактировать' }).click();
	online = false;
	await page.getByRole('button', { name: 'Другое имя' }).click();
	await expect(page.getByText('Нет связи с сервером')).toBeVisible({ timeout: 12000 });
	await expect(page.getByRole('button', { name: 'Редактировать' })).toBeDisabled();
	online = true;
	await expect(page.getByRole('button', { name: 'Редактировать' })).toBeEnabled({ timeout: 12000 });
	await expect(page.getByRole('dialog')).toHaveCount(0);
	await expect(page.getByText('Связь восстановлена')).toBeVisible();
});

test('a protected cold start with no cached identity redirects only after checking the cookie', async ({
	page
}) => {
	await guestApi(page);
	await page.route('**/api/debug/health', (r) => r.abort(), { times: 1 });
	await page.goto('/profile/account');
	await expect(page.getByRole('alert')).toContainText('Не удалось проверить');
	await expect(page).toHaveURL('/profile/account');
	await page.getByRole('button', { name: 'Повторить' }).click();
	await expect(page.getByRole('heading', { name: 'Вход' })).toBeVisible();
	await expect(page).toHaveURL(/login\?next=/);
});
