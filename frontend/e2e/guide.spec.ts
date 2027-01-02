import AxeBuilder from '@axe-core/playwright';

import { guestApi } from './api';
import { expect, test } from './browser';

test.beforeEach(async ({ page }) => guestApi(page));

test('a direct article can switch slugs and go Back without stale copy', async ({ page }) => {
	await page.goto('/guide/fair');
	const title = page.getByRole('banner').getByRole('heading', { level: 1 });
	await expect(title).toHaveText('Ярмарка');
	await expect(page.getByRole('article')).toContainText('Почти 500');
	const trigger = page.getByRole('button', { name: 'Путеводитель' });
	await trigger.click();
	const dialog = page.getByRole('dialog', { name: 'Путеводитель' });
	await dialog.getByRole('link', { name: 'Вход и правила' }).click();
	await expect(dialog).toBeHidden();
	await expect(page).toHaveURL('/guide/entry');
	await expect(page).toHaveTitle('Вход и правила · ФАН ФАН');
	await expect(title).toHaveText('Вход и правила');
	await expect(page.getByRole('heading', { name: 'Досмотр на входе' })).toBeVisible();
	await expect(page.getByRole('article')).not.toContainText('Почти 500');
	await page.goBack();
	await expect(title).toHaveText('Ярмарка');
	await expect(page.getByRole('article')).not.toContainText('Досмотр на входе');
	await page.getByRole('link', { name: 'На главную', exact: true }).click();
	await expect(page).toHaveURL('/');
});

test('the guide dialog closes on Escape and returns keyboard focus', async ({ page }) => {
	await page.goto('/guide/authors');
	const trigger = page.getByRole('button', { name: 'Путеводитель' });
	await trigger.focus();
	await trigger.press('Enter');
	await expect(page.getByRole('dialog')).toBeVisible();
	await page.keyboard.press('Escape');
	await expect(trigger).toBeFocused();
});

test('unknown slugs lead to a Russian error page', async ({ page }) => {
	await page.goto('/guide/no-such-article');
	await expect(
		page.getByRole('main').getByRole('heading', { name: 'Страница не найдена' })
	).toBeVisible();
	await expect(page.getByRole('banner').getByRole('heading')).toHaveCount(0);
});

test('the guide fits a narrow screen and has accessible navigation', async ({ page }) => {
	await page.setViewportSize({ width: 320, height: 640 });
	await page.goto('/guide/entry');
	await expect(
		page.getByRole('navigation', { name: 'Разделы' }).getByRole('link', { name: 'Главная' })
	).toHaveAttribute('aria-current', 'location');
	await expect(page.getByRole('article')).toBeVisible();
	await page.evaluate(() => document.fonts.ready);
	expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBe(320);
	const results = await new AxeBuilder({ page })
		.withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa'])
		.analyze();
	expect(results.violations).toEqual([]);
});
