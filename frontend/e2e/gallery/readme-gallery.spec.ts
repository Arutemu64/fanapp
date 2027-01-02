import type { Browser, BrowserContextOptions, Page } from '@playwright/test';

import { readFile, writeFile } from 'node:fs/promises';
import { fileURLToPath } from 'node:url';

import type { ListQuestHistoryResponse } from '../../src/lib/api/generated/types.gen';
import type { Handlers } from '../mocks/api';

import { expect, json, loggedInAs, test } from '../fixtures';
import { ApiMock } from '../mocks/api';
import { baselineHandlers } from '../mocks/defaults';
import { installSseDouble } from '../mocks/sse';
import {
	currentEventId,
	GALLERY_NOW,
	notifications,
	questStanding,
	scheduleEntries,
	singleDefile,
	subscriptions
} from './data';

const OUT_DIR = new URL('../../../docs/assets/readme-gallery/', import.meta.url);
const HEADER_OUT = new URL('../../../docs/assets/readme-header.webp', import.meta.url);
const WEBP_QUALITY = 0.85;

const HOUR_MS = 3_600_000;
const now = GALLERY_NOW.getTime();

const visitorAtFestival: Handlers = {
	...loggedInAs({ ticket: null }),
	'GET /config': json({
		festivalStartsAt: new Date(now - 2 * HOUR_MS).toISOString(),
		festivalEndsAt: new Date(now + 6 * HOUR_MS).toISOString(),
		questEnabled: true,
		questMaxAward: 100,
		scheduleChangeoverSeconds: 30
	}),
	'GET /notifications/unread-count': json({ count: 2 }),
	'GET /voting/status': json({
		canVote: true,
		status: 'open',
		votingStartsAt: new Date(now - HOUR_MS).toISOString(),
		votingEndsAt: new Date(now + 4 * HOUR_MS).toISOString()
	}),
	'GET /schedule': json({ currentEventId, entries: scheduleEntries }),
	'GET /schedule/subscriptions': json({ subscriptions }),
	'GET /voting/nominations/single': json(singleDefile),
	'GET /notifications': json({ notifications, nextCursor: null }),
	'GET /quest': json(questStanding),
	'GET /quest/history': json<ListQuestHistoryResponse>({ awards: [], nextCursor: null })
};

async function writeWebp(page: Page, png: Buffer, out: URL): Promise<void> {
	const webpBase64 = await page.evaluate(
		async ({ pngBase64, quality }) => {
			const bitmap = await createImageBitmap(
				await (await fetch(`data:image/png;base64,${pngBase64}`)).blob()
			);
			const canvas = new OffscreenCanvas(bitmap.width, bitmap.height);
			canvas.getContext('2d')?.drawImage(bitmap, 0, 0);
			const webp = await canvas.convertToBlob({ type: 'image/webp', quality });
			const bytes = new Uint8Array(await webp.arrayBuffer());
			let binary = '';
			for (const byte of bytes) binary += String.fromCharCode(byte);
			return btoa(binary);
		},
		{ pngBase64: png.toString('base64'), quality: WEBP_QUALITY }
	);
	await writeFile(out, Buffer.from(webpBase64, 'base64'));
}

async function saveWebp(page: Page, name: string): Promise<void> {
	const png = await page.screenshot({ animations: 'disabled', caret: 'hide' });
	await writeWebp(page, png, new URL(`${name}.webp`, OUT_DIR));
}

async function settle(page: Page): Promise<void> {
	await page.evaluate(() => document.fonts.ready);
	await page.waitForLoadState('networkidle');
}

test.beforeEach(async ({ page, api }) => {
	await page.clock.setFixedTime(GALLERY_NOW);
	api.use(visitorAtFestival);
});

test('schedule', async ({ page }) => {
	await page.goto('/schedule');
	await expect(
		page.getByRole('heading', { name: 'Эдвард Элрик — Стальной алхимик' })
	).toBeVisible();
	await expect(page.getByText('Сейчас на сцене', { exact: true })).toBeVisible();
	await settle(page);
	await saveWebp(page, 'schedule');
});

test('voting', async ({ page }) => {
	await page.goto('/voting/single');
	await expect(page.getByText('Твой голос')).toBeVisible();
	await settle(page);
	await saveWebp(page, 'voting');
});

test('notifications', async ({ page, api }) => {
	api.use({
		'GET /notifications/unread-count': json({ count: 0 }),
		'POST /notifications/mark-read': json({})
	});
	await page.goto('/notifications');
	await expect(page.getByText('Гардероб работает до 21:00.', { exact: false })).toBeVisible();
	await settle(page);
	await saveWebp(page, 'notifications');
});

test('map', async ({ page }) => {
	await page.goto('/map?place=main-entrance');
	const plan = page.getByRole('img', { name: 'Карта 1 этажа' });
	await expect(plan.locator('[data-point="1"][data-selected]')).toBeVisible();
	await settle(page);
	await saveWebp(page, 'map');
});

test('profile', async ({ page, api }) => {
	api.use({
		...loggedInAs({
			username: 'ПушистыйПингвин42',
			ticket: { id: 'ticket-1', barcode: '4600000000017', role: 'visitor' },
			socialIdentities: [{ provider: 'telegram', canUnlink: false }]
		})
	});
	await page.goto('/profile');
	await expect(page.getByRole('link', { name: 'Билет Привязан' })).toBeVisible();
	await expect(page.getByRole('link', { name: 'Квест 120 баллов' })).toBeVisible();
	await settle(page);
	await saveWebp(page, 'profile');
});

test('quest', async ({ page, api }) => {
	api.use(loggedInAs({ username: 'ПушистыйПингвин42' }));
	await page.goto('/profile/quest');
	await expect(page.getByRole('img', { name: 'QR-код игрока @ПушистыйПингвин42' })).toBeVisible();
	await expect(page.getByText('Место')).toBeVisible();
	await settle(page);
	await saveWebp(page, 'quest');
});

const LAPTOP: BrowserContextOptions = {
	viewport: { width: 1280, height: 720 },
	deviceScaleFactor: 1,
	isMobile: false,
	hasTouch: false
};
const IPHONE: BrowserContextOptions = {
	viewport: { width: 393, height: 852 },
	deviceScaleFactor: 2,
	isMobile: true,
	hasTouch: true
};
const IPHONE_INSETS = { top: 59, bottom: 34 };

interface DeviceFramesWindow {
	frameScreens: (screens: { desktop?: string; phone?: string; title?: string }) => Promise<void>;
}

async function captureHome(
	browser: Browser,
	options: BrowserContextOptions,
	insets?: typeof IPHONE_INSETS
): Promise<Buffer> {
	const context = await browser.newContext(options);
	await installSseDouble(context);
	await new ApiMock(context, baselineHandlers).use(visitorAtFestival).install();
	const page = await context.newPage();
	if (insets) {
		const cdp = await context.newCDPSession(page);
		await cdp.send('Emulation.setSafeAreaInsetsOverride', { insets });
	}
	await page.clock.setFixedTime(GALLERY_NOW);
	await page.goto('/');
	await expect(page.getByText('Эдвард Элрик — Стальной алхимик').first()).toBeVisible();
	await settle(page);
	const png = await page.screenshot({ animations: 'disabled', caret: 'hide' });
	await context.close();
	return png;
}

test('header', async ({ browser }) => {
	const shots = {
		desktop: await captureHome(browser, LAPTOP),
		phone: await captureHome(browser, IPHONE, IPHONE_INSETS)
	};

	const context = await browser.newContext({
		viewport: { width: 1920, height: 1080 },
		deviceScaleFactor: 1,
		isMobile: false,
		hasTouch: false
	});
	const page = await context.newPage();
	const frameHtml = await readFile(new URL('device-frames.html', import.meta.url), 'utf8');
	for (const subset of ['latin', 'cyrillic']) {
		const font = `onest-${subset}-wght-normal.woff2`;
		const path = new URL(
			`../../node_modules/@fontsource-variable/onest/files/${font}`,
			import.meta.url
		);
		await page.route(`**/${font}`, (route) => route.fulfill({ path: fileURLToPath(path) }));
	}
	await page.route('**/device-frames.html', (route) =>
		route.fulfill({ contentType: 'text/html', body: frameHtml })
	);
	await page.goto('/device-frames.html');
	await page.evaluate(
		async (urls) => {
			await (window as unknown as DeviceFramesWindow).frameScreens(urls);
		},
		{
			desktop: `data:image/png;base64,${shots.desktop.toString('base64')}`,
			phone: `data:image/png;base64,${shots.phone.toString('base64')}`
		}
	);
	const png = await page.locator('#stage').screenshot({ omitBackground: true });
	await writeWebp(page, png, HEADER_OUT);
	await context.close();
});
