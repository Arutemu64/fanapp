import AxeBuilder from '@axe-core/playwright';

import { guestApi } from './api';
import { expect, test } from './browser';
import { config } from './data';

test.beforeEach(async ({ page }) => {
	await guestApi(page);
	await page.clock.setFixedTime(new Date('2027-03-01T00:00:00Z'));
	await page.route('**/api/config', (route) => route.fulfill({ json: config }));
});

test('the hero uses venue time and home links open the guide', async ({ page }) => {
	await page.goto('/');
	await expect(page.getByText('1 апреля 2027, четверг', { exact: true })).toBeVisible();
	await expect(page.getByText('Вход с 10:30 · начало в 09:00', { exact: true })).toBeVisible();
	await expect(page.getByRole('link', { name: /ДК ГАЗ/ })).toHaveAttribute(
		'href',
		/yandex\.ru\/maps/
	);
	await expect(page.getByRole('link', { name: /Билеты/ })).toHaveAttribute(
		'href',
		'https://fancom.info/pages/Tickets'
	);
	await page.getByRole('link', { name: /Ярмарка/ }).click();
	await expect(page).toHaveURL('/guide/fair');
	await expect(page.getByRole('article')).toContainText('Почти 500');
	await page.getByRole('link', { name: 'На главную' }).click();
	await page.getByRole('link', { name: /Вход и правила/ }).click();
	await expect(page.getByRole('heading', { name: 'Досмотр на входе' })).toBeVisible();
});

test('a saved config without deployment data uses Moscow time', async ({ page }) => {
	await page.route('**/api/config', (route) =>
		route.fulfill({ json: { ...config, deployment: null } })
	);
	await page.goto('/');
	await expect(page.getByText('Вход с 10:30 · начало в 07:00', { exact: true })).toBeVisible();
});

test('a failed config read keeps articles available and can be retried', async ({ page }) => {
	await page.route(
		'**/api/config',
		(route) =>
			route.fulfill({
				status: 500,
				json: { code: 'INTERNAL_ERROR', requestId: 'server-42', detail: 'private details' }
			}),
		{ times: 1 }
	);
	await page.goto('/');
	const alert = page.getByRole('alert');
	await expect(alert).toContainText('Не удалось загрузить время фестиваля.');
	await expect(alert).toContainText('server-42');
	await expect(alert).not.toContainText('private details');
	await expect(page.getByRole('link', { name: /Вход и правила/ })).toBeVisible();
	await alert.getByRole('button', { name: 'Повторить' }).click();
	await expect(page.getByRole('heading', { name: 'До начала фестиваля' })).toBeVisible();
	await expect(alert).toHaveCount(0);
});

test('a dropped connection shows a localized retry', async ({ page }) => {
	await page.route('**/api/config', (route) => route.abort(), { times: 1 });
	await page.goto('/');
	await expect(page.getByRole('alert')).toContainText('Не удалось связаться с сервером');
	await page.getByRole('button', { name: 'Повторить' }).click();
	await expect(page.getByText('1 апреля 2027, четверг')).toBeVisible();
});

test('the clock crosses start and end without a reload', async ({ page }) => {
	await page.goto('/');
	await expect(page.getByRole('heading', { name: 'До начала фестиваля' })).toBeVisible();
	await page.clock.setFixedTime(new Date(config.festivalStartsAt));
	await expect(page.getByRole('heading', { name: 'Фестиваль идёт' })).toBeVisible();
	await expect(page.getByRole('link', { name: /Билеты/ })).toHaveCount(0);
	await page.clock.setFixedTime(new Date(config.festivalEndsAt));
	await expect(page.getByRole('heading', { name: 'Фестиваль завершён' })).toBeVisible();
	await expect(page.getByRole('link', { name: /Telegram/ })).toBeVisible();
	await expect(page.getByRole('heading', { name: 'Чем заняться' })).toHaveCount(0);
});

test('home stays accessible in light and dark mode', async ({ page }) => {
	await page.goto('/');
	await expect(page.getByRole('heading', { name: 'До начала фестиваля' })).toBeVisible();
	for (const colorScheme of ['light', 'dark'] as const) {
		await page.emulateMedia({ colorScheme });
		await expect
			.poll(() => page.evaluate(() => document.documentElement.classList.contains('dark')))
			.toBe(colorScheme === 'dark');
		const results = await new AxeBuilder({ page })
			.withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa'])
			.analyze();
		expect(results.violations).toEqual([]);
	}
});

test('invalid festival times do not break the guide or display a made-up date', async ({
	page
}) => {
	await page.route('**/api/config', (route) =>
		route.fulfill({ json: { ...config, festivalStartsAt: 'invalid' } })
	);
	await page.goto('/');
	await expect(page.getByRole('alert')).toContainText('Не удалось загрузить время фестиваля.');
	await expect(page.getByRole('link', { name: /Вход и правила/ })).toBeVisible();
});

test('a failed refresh keeps the last festival state with a warning', async ({ page }) => {
	await page.goto('/');
	await expect(page.getByRole('heading', { name: 'До начала фестиваля' })).toBeVisible();
	await page.route('**/api/config', (route) => route.fulfill({ status: 503, body: 'Unavailable' }));
	await page.clock.setFixedTime(new Date(config.festivalStartsAt));
	await expect(page.getByRole('main').getByRole('status')).toContainText(
		'Время фестиваля могло измениться.'
	);
	await expect(page.getByRole('heading', { name: 'Фестиваль идёт' })).toBeVisible();
});

test('cached festival times carry a warning until the connection returns', async ({
	page,
	context
}) => {
	// The install prompt requests this icon asynchronously, even after the page is ready.
	await page.route('**/icons/icon-512.png', (route) =>
		route.fulfill({ path: 'public/icons/icon-512.png' })
	);
	await page.goto('/');
	const main = page.getByRole('main');
	await expect(main.getByRole('heading', { name: 'До начала фестиваля' })).toBeVisible();
	await main.locator('section[aria-labelledby="hero-heading"] img').evaluate(async (image) => {
		if (image instanceof HTMLImageElement) await image.decode();
		await document.fonts.ready;
	});
	await context.setOffline(true);
	await expect(main.getByRole('status')).toContainText('Время фестиваля могло измениться.');
	await expect(main.getByRole('heading', { name: 'До начала фестиваля' })).toBeVisible();
	await context.setOffline(false);
	await expect(main.getByRole('status')).toHaveCount(0);
});
