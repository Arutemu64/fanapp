import type { Route } from '@playwright/test';

import { expect, json, loggedInAs, test } from '../fixtures';
import { publicConfig } from '../mocks/defaults';

const ENTRY_MODULE = /\/_app\/immutable\/index-[^/]+\.js$/;
const SCHEDULE_CHUNK = /\/_app\/immutable\/SchedulePage-[^/]+\.js$/;
const UNAVAILABLE_ENTRY = { status: 503, headers: { 'cache-control': 'no-store' } };
const ENTRY_LOAD_ERROR =
	/Failed to load resource.*503|dynamically imported module|Importing a module script failed/i;

test.describe('app boot', { tag: ['@smoke', '@critical', '@webkit'] }, () => {
	test('renders the home shell for a logged-out visitor', async ({ page }) => {
		await page.goto('/');

		await expect(page.getByRole('heading', { name: 'До начала фестиваля' })).toBeVisible();
		await expect(page).toHaveTitle('ФАН ФАН');
		const header = page.getByRole('banner');
		const heading = header.getByRole('heading', { level: 1, name: 'ФАН ФАН' });
		await expect(heading).toBeVisible();
		const logo = heading.locator('img');
		await expect(logo).toBeVisible();
		await expect
			.poll(() =>
				logo.evaluate((image: HTMLImageElement) => image.complete && image.naturalWidth > 0)
			)
			.toBe(true);

		const navigation = page.getByRole('navigation', { name: 'Разделы' });
		await expect(navigation.getByRole('link', { name: 'Профиль' })).toBeVisible();
		await navigation.getByRole('link', { name: 'Программа' }).click();
		await expect(header.getByRole('heading', { level: 1, name: 'Программа' })).toBeVisible();
		await expect(header.locator('img')).toHaveCount(0);
	});

	test('offers a signed-in visitor a link to attach their ticket', async ({ page, api }) => {
		api.use(loggedInAs());
		await page.goto('/');

		await expect(page.getByRole('heading', { name: 'До начала фестиваля' })).toBeVisible();
		const ticket = page.getByRole('link', { name: /Привязать билет/ });
		await expect(ticket).toBeVisible();
		await expect(ticket).toHaveAttribute('href', '/profile/ticket');
	});
});

test.describe('session check recovery', { tag: ['@critical', '@webkit'] }, () => {
	test('retries the protected destination after a session check fails on a reachable server', async ({
		page,
		api
	}) => {
		api.use({ 'GET /me': json({}, 500) });
		await page.goto('/notifications');

		await expect(page.getByText('Не удалось проверить, выполнен ли вход.')).toBeVisible();
		await expect(page).toHaveURL('/notifications');
		expect(api.countCalls('GET /notifications')).toBe(0);

		api.use(loggedInAs());
		await page.getByRole('button', { name: 'Повторить' }).click();

		await expect(page.getByRole('heading', { name: 'Уведомления' })).toBeVisible();
		await expect(page).toHaveURL('/notifications');
	});

	test('keeps the login return path when the session check times out', async ({ page, api }) => {
		const pendingIdentity = Promise.withResolvers<Route>();
		api.use(loggedInAs());
		await page.route('**/api/me', pendingIdentity.resolve, { times: 1 });

		const loginUrl = '/login?next=%2Fmap%3Ffloor%3D2';
		await page.goto(loginUrl, { waitUntil: 'commit' });
		const identityRequest = await pendingIdentity.promise;
		try {
			await expect(page.getByText('Не удалось проверить, выполнен ли вход.')).toBeVisible({
				timeout: 10_000
			});
			await expect(page).toHaveURL(loginUrl);
			await expect(page.getByRole('button', { name: 'Войти по почте' })).toHaveCount(0);
		} finally {
			await identityRequest.fulfill({ status: 500, json: {} });
		}
		await page.getByRole('button', { name: 'Повторить' }).click();

		await expect(page.getByRole('heading', { level: 1, name: 'Карта' })).toBeVisible();
		await expect(page).toHaveURL('/map?floor=2');
	});
});

test.describe('boot recovery', { tag: '@webkit' }, () => {
	test('reloads once when the entry module is temporarily unavailable', async ({
		page,
		consoleErrors
	}) => {
		consoleErrors.allow(ENTRY_LOAD_ERROR);
		let navigations = 0;
		await page.route('**/map', (route) => {
			navigations += 1;
			return route.continue();
		});
		await page.route(ENTRY_MODULE, (route) => {
			const refreshing = route.request().resourceType() === 'fetch';
			return navigations === 1 && !refreshing ? route.fulfill(UNAVAILABLE_ENTRY) : route.continue();
		});

		await page.goto('/map', { waitUntil: 'commit' });

		await expect(page.getByRole('heading', { level: 1, name: 'Карта' })).toBeVisible();
		expect(navigations).toBe(2);
	});

	test('offers a manual reload when the entry module still fails', async ({
		page,
		consoleErrors
	}) => {
		consoleErrors.allow(ENTRY_LOAD_ERROR);
		await page.route(ENTRY_MODULE, (route) => route.fulfill(UNAVAILABLE_ENTRY));
		await page.goto('/map', { waitUntil: 'commit' });

		const retry = page.getByRole('button', { name: 'Обновить страницу' });
		await expect(retry).toBeVisible();
		await expect(retry).toBeFocused();
		await page.unroute(ENTRY_MODULE);
		await retry.press('Enter');

		await expect(page.getByRole('heading', { level: 1, name: 'Карта' })).toBeVisible();
	});

	test('navigates directly to the target route when a lazy page chunk fails once', async ({
		page,
		consoleErrors
	}) => {
		consoleErrors.allow(ENTRY_LOAD_ERROR);
		await page.goto('/');
		await expect(page.getByRole('heading', { name: 'До начала фестиваля' })).toBeVisible();

		let failedOnce = false;
		await page.route(SCHEDULE_CHUNK, (route) => {
			if (!failedOnce && route.request().resourceType() !== 'fetch') {
				failedOnce = true;
				return route.fulfill(UNAVAILABLE_ENTRY);
			}
			return route.continue();
		});

		await page
			.getByRole('navigation', { name: 'Разделы' })
			.getByRole('link', { name: 'Программа' })
			.click();

		await expect(
			page.getByRole('banner').getByRole('heading', { level: 1, name: 'Программа' })
		).toBeVisible();
		await expect(page).toHaveURL('/schedule');
		expect(failedOnce).toBe(true);
	});
});

test('festival day shows the current act, the next three and a later subscription', async ({
	page,
	api
}) => {
	const entries = Array.from({ length: 6 }, (_, i) => ({
		id: String(i),
		type: 'event',
		title: `Номер ${i}`,
		number: i + 1,
		durationSeconds: 120,
		isSkipped: i === 1,
		nominationTitle: null,
		position: i + 1
	}));
	api.use(loggedInAs()).use({
		'GET /config': {
			json: { ...publicConfig, festivalStartsAt: new Date(Date.now() - 60000).toISOString() }
		},
		'GET /schedule': { json: { entries, currentEventId: '0' } },
		'GET /schedule/subscriptions': {
			json: { subscriptions: [{ id: 'sub', event: entries[5], leadMinutes: 15 }] }
		}
	});
	await page.goto('/');
	const stage = page.getByRole('region', { name: 'Сейчас на сцене' });
	await expect(stage).toContainText('Номер 0');
	const upcoming = page.getByRole('region', { name: 'Дальше' });
	await expect(upcoming.getByRole('listitem')).toHaveCount(4);
	await expect(upcoming).not.toContainText('Номер 1');
	await expect(upcoming.getByRole('listitem').last()).toContainText('Из твоих подписок');
	await expect(upcoming.getByRole('listitem').last()).toContainText('Номер 5');
	await expect(page.getByRole('link', { name: /Подписаться на выступления/ })).toHaveCount(0);
	await expect(page.getByRole('link', { name: /Привязать билет/ })).toBeVisible();
});
