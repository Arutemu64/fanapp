import AxeBuilder from '@axe-core/playwright';

import { guestApi } from './api';
import { expect, test } from './browser';

test.beforeEach(async ({ page }) => {
	await guestApi(page);
});

test.describe('map', () => {
	test('a place picked in the list lights up, is named under the plan and passes accessibility', async ({
		page
	}) => {
		await page.goto('/map');
		await expect(page.getByRole('heading', { level: 1, name: 'Карта' })).toBeVisible();
		const row = page.getByRole('button', { name: /Женский туалет/ });

		await row.click();

		await expect(row).toHaveAttribute('aria-pressed', 'true');
		await expect(page.getByRole('status').filter({ hasText: 'Женский туалет' })).toBeVisible();

		await page.screenshot({ path: test.info().outputPath('map.png') });
		for (const colorScheme of ['light', 'dark'] as const) {
			await page.emulateMedia({ colorScheme });
			await expect
				.poll(() => page.evaluate(() => document.documentElement.scrollWidth <= innerWidth))
				.toBe(true);
			const results = await new AxeBuilder({ page })
				.withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa'])
				.analyze();
			expect(results.violations).toEqual([]);
		}

		await row.click();
		await expect(row).toHaveAttribute('aria-pressed', 'false');
	});

	test('tapping a zone lights every zone with its number, and tapping again clears it', async ({
		page
	}) => {
		await page.goto('/map');
		await expect(page.getByRole('img', { name: 'Карта 1 этажа' })).toBeVisible();

		await page.getByRole('radio', { name: '2 и 3 этажи' }).click();
		const plan = page.getByRole('img', { name: 'Карта 2 и 3 этажа' });
		await expect(plan).toBeVisible();
		await expect(page.getByRole('button', { name: /Just Dance/ })).toBeVisible();
		await expect(page.getByRole('button', { name: /Женский туалет/ })).toHaveCount(0);

		const photoZones = plan.locator('[data-point="7"]');
		await expect(photoZones).toHaveCount(4);

		await photoZones.first().click();
		await expect(page).toHaveURL('/map?place=photo-zone');

		await expect(plan.locator('[data-selected]')).toHaveCount(4);
		await expect(plan.locator('[data-point="7"][data-selected]')).toHaveCount(4);
		await expect(plan.locator('[data-point="8"]')).toHaveCSS('opacity', '1');
		await expect(page.getByRole('status').filter({ hasText: 'Фотозона' })).toBeVisible();
		await expect(page.getByRole('button', { name: /Фотозона/ })).toHaveAttribute(
			'aria-pressed',
			'true'
		);

		await photoZones.last().click();
		await expect(plan.locator('[data-selected]')).toHaveCount(0);
	});

	test('a search finds a place on the other floor and switches the plan there', async ({
		page
	}) => {
		await page.goto('/map');

		await page.getByRole('searchbox', { name: 'Поиск по карте' }).fill('туалет');

		const results = page.getByRole('main').getByRole('listitem');
		await expect(results).toHaveCount(2);
		await expect(page.getByRole('status').filter({ hasText: 'Показано 2 из' })).toBeVisible();

		const mens = page.getByRole('button', { name: /Мужской туалет/ });
		await expect(mens).toContainText('2 и 3 этажи');
		await mens.click();

		await expect(page.getByRole('img', { name: 'Карта 2 и 3 этажа' })).toBeVisible();
		await expect(page.getByRole('radio', { name: '2 и 3 этажи' })).toBeChecked();
		await expect(mens).toHaveAttribute('aria-pressed', 'true');
		await expect(page.getByRole('status').filter({ hasText: 'Мужской туалет' })).toBeVisible();
	});

	test('deep links, Back navigation and tab memory keep floor selection in step', async ({
		page
	}) => {
		await page.goto('/');
		await page
			.getByRole('navigation', { name: 'Разделы' })
			.getByRole('link', { name: 'Карта' })
			.click();
		await expect(page).toHaveURL('/map');

		await page.getByRole('radio', { name: '2 и 3 этажи' }).click();
		await expect(page).toHaveURL('/map?floor=floor-2-3');
		await page.getByRole('button', { name: /Фотозона/ }).click();
		await expect(page).toHaveURL('/map?place=photo-zone');

		// Floor and place selections replace history so Back returns directly to Home.
		await page.goBack();
		await expect(page).toHaveURL('/');

		// Re-entering via the tab bar restores the last map selection.
		await page
			.getByRole('navigation', { name: 'Разделы' })
			.getByRole('link', { name: 'Карта' })
			.click();
		await expect(page).toHaveURL('/map?place=photo-zone');
		await expect(page.getByRole('radio', { name: '2 и 3 этажи' })).toBeChecked();
		const photoZone = page.getByRole('button', { name: /Фотозона/ });
		await expect(photoZone).toHaveAttribute('aria-pressed', 'true');

		await photoZone.click();
		await expect(page).toHaveURL('/map?floor=floor-2-3');

		await page.getByRole('radio', { name: '1 этаж' }).click();
		await expect(page).toHaveURL('/map');
	});

	test('a search with no match says so, and clearing it brings the list back', async ({ page }) => {
		await page.goto('/map');
		const search = page.getByRole('searchbox', { name: 'Поиск по карте' });

		await search.fill('бассейн');
		await expect(page.getByText('Ничего не нашлось')).toBeVisible();

		await page.getByRole('button', { name: 'Очистить поиск' }).click();
		await expect(search).toHaveValue('');
		await expect(page.getByRole('button', { name: /Женский туалет/ })).toBeVisible();
	});
});
