import { fileURLToPath } from 'node:url';

import type { QuestAwardItemResponse } from '../src/lib/api/generated/index.js';

import { guestApi, readSavedCache } from './api';
import { expect, test } from './browser';
import { config, visitor } from './data';
import { inspect } from './inspect';
import { staffApi } from './staff';

test('limits the menu and checks direct links and disabled quests', async ({ page }) => {
	await staffApi(page, ['quest:manage']);
	await page.route('**/api/quest/awards**', (r) =>
		r.fulfill({ json: { awards: [], nextCursor: null } })
	);
	await page.goto('/tools');
	await expect(page.getByRole('main').getByRole('link')).toHaveCount(1);
	await inspect(page, 'tools');
	await page.getByRole('link', { name: /Квест/ }).click();
	await expect(page.getByRole('heading', { name: 'Все начисления' })).toBeVisible();
	await expect(page.getByRole('button', { name: 'Сканировать код игрока' })).toHaveCount(0);
	await page.route('**/api/config', (r) => r.fulfill({ json: config }));
	await page.reload();
	await expect(page.getByText('У тебя нет доступа к начислению баллов')).toBeVisible();
	await page.route('**/api/me', (r) => r.fulfill({ json: visitor }));
	await page.goto('/tools');
	await expect(page.getByText('У тебя нет доступа к этому разделу')).toBeVisible();
});

test.describe('offline quest', () => {
	test.use({ serviceWorkers: 'allow' });

	test('scans offline, stops the camera and replays one award after restart', async ({
		page,
		context,
		browserName
	}) => {
		test.slow();
		const sent: unknown[] = [];
		await page.exposeFunction('recordAward', (body: unknown) => sent.push(body));
		await page.addInitScript(
			({ visitor, config, browserName }) => {
				const send = window.fetch.bind(window);
				window.fetch = async (input, init) => {
					const req = new Request(input, init);
					const path = new URL(req.url).pathname;
					if (!path.startsWith('/api/')) return send(input, init);
					if (!navigator.onLine) throw new TypeError('offline');
					if (path === '/api/debug/health') return Response.json({ status: 'healthy' });
					if (path === '/api/me')
						return Response.json({
							...visitor,
							role: 'volunteer',
							permissions: ['quest:award', 'users:read']
						});
					if (path === '/api/config') return Response.json({ ...config, questEnabled: true });
					if (path === '/api/quest/awards') {
						if (req.method === 'POST') {
							const body = (await req.json()) as {
								awardId: string;
								userNumber: number;
								amount: number;
								message: string;
							};
							const recordAward = Reflect.get(window, 'recordAward') as (
								payload: unknown
							) => Promise<void>;
							await recordAward({ ...body, owner: req.headers.get('X-Expected-User-Id') });
							return Response.json({ awardId: body.awardId });
						}
						return Response.json({ awards: [], nextCursor: null });
					}
					return Response.json({});
				};
				Object.defineProperty(navigator, 'mediaDevices', {
					value: {
						getUserMedia() {
							if (browserName === 'webkit')
								return Promise.reject(new DOMException('Denied', 'NotAllowedError'));
							const canvas = document.createElement('canvas');
							canvas.getContext('2d')?.fillRect(0, 0, 100, 100);
							const stream = canvas.captureStream();
							Reflect.set(window, 'track', stream.getVideoTracks()[0]);
							return Promise.resolve(stream);
						}
					}
				});
			},
			{ visitor, config, browserName }
		);
		await page.goto('/tools/quest');
		const scan = page.getByRole('button', { name: 'Сканировать код игрока' });
		await expect(scan).toBeVisible();
		await page.waitForFunction(() => navigator.serviceWorker.controller !== null);
		await expect.poll(() => readSavedCache(page)).toContain('quest:award');
		await context.setOffline(true);
		await page.reload();
		await scan.click();
		// eslint-disable-next-line playwright/no-conditional-in-test -- WebKit lacks fake video capture
		if (browserName === 'chromium') {
			await page.waitForFunction(
				() => (Reflect.get(window, 'track') as MediaStreamTrack | undefined)?.readyState === 'live'
			);
			await page.getByRole('button', { name: 'Закрыть' }).click();
			await page.waitForFunction(
				() => (Reflect.get(window, 'track') as MediaStreamTrack | undefined)?.readyState === 'ended'
			);
			await scan.click();
		}
		const chooser = page.waitForEvent('filechooser');
		await page.getByRole('button', { name: 'Выбрать из галереи' }).click();
		await (await chooser).setFiles(fileURLToPath(new URL('./media/quest-qr.png', import.meta.url)));
		await expect(page.getByRole('heading', { name: 'Игрок с ID 482913' })).toBeVisible();
		await page.getByRole('textbox', { name: 'Баллы' }).fill('15');
		await page.getByRole('textbox', { name: 'За что' }).fill('Викторина');
		await inspect(page, 'award');
		await page.getByRole('button', { name: 'Начислить', exact: true }).click();
		await expect(scan).toBeVisible();
		await expect.poll(() => readSavedCache(page)).toContain('Викторина');
		await page.goto('/tools/users');
		await expect(page).toHaveURL(/\/tools$/);
		await expect(page.getByRole('main').getByRole('link')).toHaveCount(1);
		expect(sent).toEqual([]);
		await context.setOffline(false);
		await expect
			.poll(() => sent)
			.toEqual([
				{
					owner: visitor.id,
					userNumber: 482913,
					amount: 15,
					message: 'Викторина',
					awardId: expect.any(String)
				}
			]);
		await expect.poll(() => readSavedCache(page)).not.toContain('Викторина');
		await page.reload();
		await expect(page.getByRole('heading', { name: 'Инструменты' })).toBeVisible();
		expect(sent).toHaveLength(1);
	});
});

test('finds a player, enforces the award cap and cancels a confirmed award', async ({ page }) => {
	await staffApi(page, ['quest:award']);
	const player = {
		id: 'player',
		number: 482913,
		username: 'РыжийКот',
		avatarSeed: 'sample',
		points: 10
	};
	const awards: QuestAwardItemResponse[] = [];
	await page.route('**/api/quest/players?*', (r) => r.fulfill({ json: { players: [player] } }));
	await page.route(/\/api\/quest\/awards(\?.*)?$/, (r) => {
		if (r.request().method() === 'GET') return r.fulfill({ json: { awards, nextCursor: null } });
		const { awardId, amount, message, userNumber } = r.request().postDataJSON() as {
			awardId: string;
			amount: number;
			message: string;
			userNumber: number;
		};
		expect(userNumber).toBe(player.number);
		awards.push({
			id: awardId,
			amount,
			message,
			user: player,
			createdAt: config.festivalStartsAt,
			cancelledAt: null,
			canCancel: true,
			awardedBy: null
		});
		return r.fulfill({ status: 201, json: { awardId } });
	});
	await page.route('**/api/quest/awards/*/cancel', (r) => {
		const award = awards[0];
		if (!award) throw new Error('Expected award');
		expect(r.request().url()).toContain(award.id);
		award.cancelledAt = config.festivalEndsAt;
		return r.fulfill({ status: 204 });
	});
	await page.goto('/tools/quest');
	await page.getByRole('searchbox', { name: /Или найди по имени/ }).fill('Рыж');
	await page.getByRole('button', { name: /@РыжийКот/ }).click();
	await page.getByRole('textbox', { name: 'Баллы' }).fill('500');
	await page.getByRole('textbox', { name: 'За что' }).fill('Конкурс');
	const submit = page.getByRole('button', { name: 'Начислить', exact: true });
	await submit.click();
	await expect(page.getByRole('alert')).toHaveText('Введи целое число от 1 до 100');
	expect(awards).toHaveLength(0);
	await page.getByRole('button', { name: '20', exact: true }).click();
	await submit.click();
	await expect(page.getByText('Конкурс', { exact: true })).toBeVisible();
	expect(awards).toMatchObject([{ amount: 20, message: 'Конкурс' }]);
	await page.getByRole('button', { name: 'Отменить', exact: true }).click();
	await page.getByRole('alertdialog').getByRole('button', { name: 'Отменить начисление' }).click();
	await expect(page.getByText('Отменено', { exact: true })).toBeVisible();
});

test('keeps the full staff deep link for a guest', async ({ page }) => {
	await guestApi(page);
	const destination = '/tools/users?role=volunteer&ticket=yes';
	await page.goto(destination);
	await expect(page.getByRole('heading', { name: 'Вход' })).toBeVisible();
	expect(new URL(page.url()).searchParams.get('next')).toBe(destination);
});

test('removes access to an open staff tool when the same account loses permission', async ({
	page,
	context
}) => {
	await staffApi(page, ['notifications:send']);
	await page.route('**/api/notifications/broadcasts**', (r) =>
		r.fulfill({ json: { mailings: [], nextCursor: null } })
	);
	await page.goto('/tools/broadcast');
	await page.getByRole('textbox', { name: 'Текст уведомления' }).fill('Объявление');
	await context.setOffline(true);
	await expect(page.getByRole('heading', { name: 'Раздел доступен только онлайн' })).toBeVisible();
	await page.route('**/api/me', (r) =>
		r.fulfill({ json: { ...visitor, role: 'volunteer', permissions: ['users:read'] } })
	);
	await context.setOffline(false);
	await expect(page.getByRole('alert')).toContainText('нет доступа');
	await expect(page.getByRole('textbox', { includeHidden: true })).toHaveCount(0);
});
