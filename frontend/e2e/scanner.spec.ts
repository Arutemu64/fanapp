import { readFile } from 'node:fs/promises';
import { fileURLToPath } from 'node:url';

import { guestApi } from './api';
import { expect, test } from './browser';
import { visitor } from './data';
const camera = fileURLToPath(new URL('./media/ticket-qr.mjpeg', import.meta.url));
test.use({
	launchOptions: async ({ browserName }, use) => {
		if (browserName !== 'chromium') return use({});
		await use({
			args: [
				'--use-fake-ui-for-media-stream',
				'--use-fake-device-for-media-stream',
				'--use-file-for-fake-video-capture=' + camera
			]
		});
	}
});

test('the scanner submits a ticket from a camera or gallery and closes', async ({
	page,
	browserName
}) => {
	await guestApi(page);
	await page.route('**/api/me', (r) => r.fulfill({ json: visitor }));
	await page.route('**/api/me/ticket', (r) =>
		r.fulfill({ status: 404, json: { code: 'TICKET_NOT_FOUND' } })
	);
	// eslint-disable-next-line playwright/no-conditional-in-test -- WebKit lacks fake video capture
	if (browserName === 'webkit') {
		await page.addInitScript(() => {
			Object.defineProperty(navigator, 'mediaDevices', {
				value: {
					getUserMedia() {
						return Promise.reject(new DOMException('Denied', 'NotAllowedError'));
					}
				}
			});
		});
	}
	await page.goto('/profile/ticket');
	await page.getByRole('button', { name: 'Сканировать билет' }).click();
	// eslint-disable-next-line playwright/no-conditional-in-test -- WebKit exercises the gallery fallback instead
	if (browserName === 'webkit') {
		// The camera fixture contains one JPEG frame. WebKit accepts it through the gallery.
		// eslint-disable-next-line playwright/no-conditional-expect -- asserts the WebKit permission-denied banner before opening the gallery
		await expect(page.getByText(/Нет доступа к камере/)).toBeVisible();
		const chooser = page.waitForEvent('filechooser');
		await page.getByRole('button', { name: 'Выбрать из галереи' }).click();
		await (
			await chooser
		).setFiles({ name: 'ticket.jpg', mimeType: 'image/jpeg', buffer: await readFile(camera) });
	}
	await expect(page.getByRole('textbox', { name: 'Номер билета' })).toHaveValue(
		'1234567890123456',
		{ timeout: 15000 }
	);
	await expect(page.getByRole('alert')).toHaveText('Билет не найден');
	await expect(page.getByRole('dialog')).toHaveCount(0);
});
