import type { Page } from '@playwright/test';

import { guestApi } from './api';
import { expect, test } from './browser';

test.beforeEach(async ({ page }) => guestApi(page));

async function stageWaitingUpdate(page: Page, { emitControllerChange = true } = {}) {
	await page.addInitScript((emitControllerChange) => {
		const APPLIED = 'e2e:update-applied';
		const container = new EventTarget();
		const waiting = {
			state: 'installed',
			addEventListener() {},
			postMessage(message: unknown) {
				if (message !== 'skipWaiting') return;
				sessionStorage.setItem(APPLIED, '1');
				if (emitControllerChange) {
					setTimeout(() => container.dispatchEvent(new Event('controllerchange')));
				}
			}
		};
		const registration = Object.assign(new EventTarget(), {
			waiting: sessionStorage.getItem(APPLIED) ? null : waiting,
			installing: null,
			update: () => Promise.resolve()
		});
		Object.defineProperty(navigator, 'serviceWorker', {
			configurable: true,
			value: {
				controller: {},
				ready: Promise.resolve(registration),
				register: () => Promise.resolve(registration),
				addEventListener: container.addEventListener.bind(container),
				removeEventListener: container.removeEventListener.bind(container)
			}
		});
	}, emitControllerChange);
}

const waitForUpdateApplied = (page: Page) =>
	page.waitForFunction(() => sessionStorage.getItem('e2e:update-applied') === '1');

test.describe('app update', { tag: '@webkit' }, () => {
	test('marks the Profile tab and offers the update on the hub', async ({ page }) => {
		await stageWaitingUpdate(page);
		await page.goto('/profile');

		await expect(
			page.getByRole('navigation', { name: 'Разделы' }).getByRole('link', { name: /обновление/ })
		).toHaveAccessibleName(/^Профиль/);

		await page.getByRole('button', { name: /Обновить приложение/ }).click();
		await waitForUpdateApplied(page);
		await expect(page.getByRole('button', { name: /Обновить приложение/ })).toHaveCount(0);
	});

	test('applies a waiting update at the next page change', async ({ page }) => {
		await stageWaitingUpdate(page);
		await page.goto('/profile');
		await page.evaluate(() => Object.assign(window, { e2eSamePage: true }));

		await page
			.getByRole('navigation', { name: 'Разделы' })
			.getByRole('link', { name: 'Главная' })
			.click();

		await expect(page).toHaveURL(/\/$/);
		await waitForUpdateApplied(page);
		await page.waitForFunction(() => !('e2eSamePage' in window));
	});

	test('loads the tapped destination when the update receives no controller change', async ({
		page
	}) => {
		await page.clock.install();
		await stageWaitingUpdate(page, { emitControllerChange: false });
		await page.goto('/profile');
		await page.evaluate(() => Object.assign(window, { e2eSamePage: true }));

		await page
			.getByRole('navigation', { name: 'Разделы' })
			.getByRole('link', { name: 'Главная' })
			.click();
		await waitForUpdateApplied(page);
		await page.clock.fastForward(3_000);

		await expect(page).toHaveURL('/');
		await expect(page.getByRole('heading', { name: 'ФАН ФАН' })).toBeVisible();
		await page.waitForFunction(() => !('e2eSamePage' in window));
	});

	test('shows no mark without a waiting update', async ({ page }) => {
		await page.goto('/profile');
		await expect(page.getByRole('main')).toBeVisible();
		await expect(page.getByRole('button', { name: /Обновить приложение/ })).toHaveCount(0);
		await expect(
			page.getByRole('navigation', { name: 'Разделы' }).getByRole('link', { name: /обновление/ })
		).toHaveCount(0);
	});
});
