import { guestApi, readSavedCache } from './api';
import { expect, test } from './browser';
import { config, visitor } from './data';
import { inspect } from './inspect';

test('linking a ticket refreshes the account and hides the form', async ({ page }) => {
	await guestApi(page);
	let barcode = '';
	await page.route('**/api/me', (r) =>
		r.fulfill({
			json: { ...visitor, ticket: barcode ? { id: 'one', role: 'visitor', barcode } : null }
		})
	);
	await page.route('**/api/me/ticket', (r) => {
		const body = r.request().postDataJSON() as { barcode: string };
		barcode = body.barcode;
		return r.fulfill({ status: 204 });
	});
	await page.goto('/profile/ticket');
	const field = page.getByRole('textbox', { name: 'Номер билета' });
	await expect(field).toBeVisible();
	await inspect(page, 'ticket');
	await field.fill(' 1234567890123456 ');
	await page.getByRole('button', { name: 'Привязать билет' }).click();
	await expect(field).toHaveCount(0);
	await expect(page.getByText('1234567890123456')).toBeVisible();
	expect(barcode).toBe('1234567890123456');
});

test.describe('offline attendee', () => {
	test.use({ serviceWorkers: 'allow' });

	test('reloads a quest badge offline and replays feedback once after restart', async ({
		page,
		context
	}) => {
		test.slow();
		const messages: string[] = [];
		await page.exposeFunction('recordFeedback', (text: string) => messages.push(text));
		await page.addInitScript(
			({ visitor, config }) => {
				const send = window.fetch.bind(window);
				window.fetch = async (input, init) => {
					const request = new Request(input, init);
					const path = new URL(request.url).pathname;
					if (!path.startsWith('/api/')) return send(input, init);
					if (!navigator.onLine) throw new TypeError('Offline');
					if (path === '/api/debug/health') return Response.json({ status: 'healthy' });
					if (path === '/api/me') return Response.json({ ...visitor, number: 123456 });
					if (path === '/api/config') return Response.json({ ...config, questEnabled: true });
					if (path === '/api/quest')
						return Response.json({ points: 42, rank: 1, leaderboardEntries: [], ownEntry: null });
					if (path === '/api/quest/history')
						return Response.json({
							awards: [
								{
									id: '1',
									message: 'Викторина',
									amount: 42,
									createdAt: new Date().toISOString(),
									cancelledAt: null
								}
							],
							nextCursor: null
						});
					if (path === '/api/feedback') {
						const body = (await request.json()) as { text: string; feedbackId: string };
						const record = Reflect.get(window, 'recordFeedback') as (
							entry: string
						) => Promise<void>;
						await record([request.headers.get('X-Expected-User-Id'), body.text].join('/'));
						return Response.json({ feedbackId: body.feedbackId }, { status: 201 });
					}
					return Response.json({});
				};
			},
			{ visitor, config }
		);
		await page.goto('/profile/quest');
		await expect(page.getByText('42', { exact: true })).toBeVisible();
		await page.waitForFunction(() => navigator.serviceWorker.controller !== null);
		await expect.poll(() => readSavedCache(page)).toContain('Викторина');
		await context.setOffline(true);
		await page.reload();
		await expect(page.getByRole('img', { name: 'QR-код игрока @Anya' })).toBeVisible();
		await expect(page.getByText('42', { exact: true })).toBeVisible();
		await inspect(page, 'quest');
		await page.getByRole('tab', { name: 'История' }).click();
		await expect(page.getByText('Викторина')).toBeVisible();
		await page.goto('/feedback');
		const field = page.getByRole('textbox', { name: 'Твоё сообщение' });
		await expect(field).toBeVisible();
		await inspect(page, 'feedback');
		await field.fill('  Отличная викторина  ');
		await page.getByRole('button', { name: 'Отправить сообщение' }).click();
		await expect(field).toHaveValue('');
		await expect.poll(() => readSavedCache(page)).toContain('Отличная викторина');
		await page.reload();
		await expect(field).toBeVisible();
		expect(messages).toEqual([]);
		await context.setOffline(false);
		await expect.poll(() => messages).toEqual([visitor.id + '/Отличная викторина']);
		await expect.poll(() => readSavedCache(page)).not.toContain('Отличная викторина');
		await page.reload();
		await expect(field).toBeVisible();
		expect(messages).toHaveLength(1);
	});
});
