import type {
	GetVotingStatusOutput,
	PublicConfigDto,
	ScheduleDto,
	UnreadNotificationsCountOutput
} from '../../src/lib/api/generated/types.gen';

import { expect, test } from '../fixtures';
import { json, problem } from '../mocks/api';
import { deployment } from '../mocks/defaults';
import { loggedInAs } from '../mocks/personas';
import { savedCache } from '../support/cache';

test.describe('installed app shell', { tag: '@webkit' }, () => {
	test.use({ serviceWorkers: 'allow' });

	test('opens the map from the installed service worker while offline', async ({
		page,
		context,
		api
	}) => {
		await page.goto('/');
		await expect(page.getByRole('heading', { level: 1, name: 'ФАН ФАН' })).toBeVisible();
		await page.waitForFunction(() => navigator.serviceWorker.controller !== null);
		api.use({ 'GET /me': (route) => route.abort(), 'GET /debug/health': (route) => route.abort() });
		await context.setOffline(true);
		await page.goto('/map');

		await expect(page.getByRole('heading', { level: 1, name: 'Карта' })).toBeVisible();
	});
});

test.describe('offline', { tag: ['@critical', '@webkit'] }, () => {
	test('restores venue time on an offline reload', async ({ page, api }) => {
		api.use({
			'GET /config': json<PublicConfigDto>({
				festival_starts_at: '2090-01-01T18:30:00Z',
				festival_ends_at: '2090-01-02T18:30:00Z',
				quest_enabled: false,
				quest_max_award: 100,
				schedule_changeover_seconds: 30,
				deployment: { ...deployment, timezone: 'Asia/Tokyo' }
			})
		});
		await page.goto('/');
		await expect(page.getByText(/03:30/)).toBeVisible();
		await expect.poll(() => savedCache(page)).toContain('Asia/Tokyo');
		await api.goOffline(page);
		await page.reload();
		await expect(page.getByText(/03:30/)).toBeVisible();
	});

	test('voting shows the online-only state when the network is down', async ({ page, api }) => {
		api.use({
			'GET /voting/status': (route) => route.abort(),
			'GET /voting/nominations': (route) => route.abort()
		});
		await page.goto('/voting');

		await expect(page.getByText('Раздел доступен только онлайн')).toBeVisible();
	});

	test('the connection banner re-checks on tap and confirms the recovery', async ({
		page,
		api
	}) => {
		await page.goto('/');
		await expect(page.getByRole('heading', { level: 1, name: 'ФАН ФАН' })).toBeVisible();

		api.use({ 'GET /debug/health': (route) => route.abort() });
		await page.evaluate(() => window.dispatchEvent(new Event('offline')));
		await expect(page.getByRole('status').getByText('Нет связи с сервером')).toBeAttached();

		api.use({ 'GET /debug/health': json({ status: 'healthy' }) });
		await page.getByRole('button', { name: 'Повторить' }).click();

		await expect(page.getByRole('status').getByText('Связь восстановлена')).toBeAttached({
			timeout: 10_000
		});
		await expect(page.getByRole('button', { name: 'Повторить' })).toHaveCount(0);
	});

	test('after reconnecting, the banner says it is updating until the screen has reloaded', async ({
		page,
		api
	}) => {
		const hour = 3_600_000;
		api.use({
			'GET /config': json<PublicConfigDto>({
				deployment,
				festival_starts_at: new Date(Date.now() - hour).toISOString(),
				festival_ends_at: new Date(Date.now() + 24 * hour).toISOString(),
				quest_enabled: false,
				quest_max_award: 100,
				schedule_changeover_seconds: 30
			}),
			'GET /schedule': json<ScheduleDto>({
				current_event_id: 'event-1',
				entries: [
					{
						type: 'event',
						id: 'event-1',
						number: 1,
						title: 'Одиночное дефиле',
						duration_seconds: 300,
						is_skipped: false,
						nomination_title: null,
						position: 1
					}
				]
			}),
			'GET /voting/status': json<GetVotingStatusOutput>({
				can_vote: false,
				status: 'not_authenticated',
				voting_starts_at: new Date(Date.now() - hour).toISOString(),
				voting_ends_at: new Date(Date.now() + 24 * hour).toISOString()
			})
		});
		await page.clock.install();
		await page.goto('/');
		await expect(page.getByText('Одиночное дефиле')).toBeVisible();
		await expect(page.getByRole('heading', { name: 'Голосование открыто' })).toBeVisible();
		await expect(page.getByText('Создать аккаунт')).toBeVisible();

		api.use({ 'GET /debug/health': (route) => route.abort() });
		await page.evaluate(() => window.dispatchEvent(new Event('offline')));
		await expect(page.getByRole('status').getByText('Нет связи с сервером')).toBeAttached();

		await page.clock.fastForward('01:05');

		let reconnect = () => {};
		const reconnected = new Promise<void>((resolve) => (reconnect = resolve));
		let release = () => {};
		const released = new Promise<void>((resolve) => (release = resolve));
		api.use({
			'GET /debug/health': async () => {
				await reconnected;
				return json({ status: 'healthy' });
			},
			'GET /voting/status': async () => {
				await released;
				return json({
					can_vote: false,
					status: 'not_authenticated',
					voting_starts_at: null,
					voting_ends_at: null
				});
			}
		});
		await page.getByRole('button', { name: 'Повторить' }).click();
		reconnect();

		await expect(page.getByRole('status').getByText('Обновляем…')).toBeAttached();
		release();
		await expect(page.getByRole('status').getByText('Связь восстановлена')).toBeAttached();
	});

	test('manual feedback retries reuse the ID until conflict or success', async ({ page, api }) => {
		const ids: string[] = [];
		api.use({
			...loggedInAs(),
			'POST /feedback': (route) => {
				const body = route.request().postDataJSON() as { feedback_id: string };
				ids.push(body.feedback_id);
				if (ids.length === 1) return problem('INTERNAL_ERROR', 500);
				if (ids.length === 2) return problem('FEEDBACK_ALREADY_EXISTS', 409);
				return json({ feedback_id: body.feedback_id }, 201);
			}
		});
		await page.goto('/feedback');
		const field = page.getByRole('textbox', { name: 'Твоё сообщение' });
		const send = page.getByRole('button', { name: 'Отправить сообщение' });
		await field.fill('Спасибо');
		await send.click();
		await send.click();
		await send.click();
		await expect(field).toHaveValue('');
		await field.fill('Спасибо');
		await send.click();
		await expect(field).toHaveValue('');
		expect(ids).toHaveLength(4);
		expect(ids[1]).toBe(ids[0]);
		expect(ids[2]).not.toBe(ids[1]);
		expect(ids[3]).not.toBe(ids[2]);
	});

	test('feedback written offline survives reopening the app and goes out once on reconnect', async ({
		page,
		api
	}) => {
		const sent: unknown[] = [];
		api.use({
			...loggedInAs(),
			'POST /feedback': (route) => {
				sent.push(route.request().postDataJSON());
				return json({ feedback_id: 'feedback-1' }, 201);
			}
		});
		await page.goto('/feedback');
		const field = page.getByRole('textbox', { name: 'Твоё сообщение' });
		await expect(field).toBeVisible();
		await expect.poll(() => savedCache(page)).toContain('listUserNotifications');
		await api.goOffline(page);
		await expect(page.getByRole('status').getByText('Нет связи с сервером')).toBeAttached();

		await field.fill('Карта зала очень помогла');
		await page.getByRole('button', { name: 'Отправить сообщение' }).click();

		await expect(page.getByText('Отправим, когда появится связь')).toBeVisible({
			timeout: 10_000
		});
		await expect(field).toHaveValue('');
		await expect(page.getByRole('status').getByText('1 действие ждёт отправки')).toBeAttached();
		await expect.poll(() => savedCache(page)).toContain('Карта зала очень помогла');
		// Stop the old page's recovery probe before restoring the network.
		await page.goto('about:blank');
		expect(api.countCalls('POST /feedback')).toBe(0);

		api.reconnect();
		await page.goto('/feedback');

		await expect(page.getByText('Спасибо, сообщение отправлено')).toBeVisible();
		expect(api.countCalls('POST /feedback')).toBe(1);
		expect(sent).toEqual([
			{
				feedback_id: expect.stringMatching(/^[0-9a-f]{8}-[0-9a-f]{4}-7/),
				text: 'Карта зала очень помогла'
			}
		]);
	});

	test('replays interrupted feedback with the original ID and account after reload', async ({
		page,
		api
	}) => {
		const owner = '01890000-0000-7000-8000-000000000022';
		const attempts: unknown[] = [];
		let reconnect = false;
		api.use({
			...loggedInAs({ id: owner }),
			'POST /feedback': (route) => {
				const request = route.request();
				attempts.push({
					body: request.postDataJSON() as unknown,
					owner: request.headers()['x-expected-user-id']
				});
				if (!reconnect) return route.abort();
				return json({ feedback_id: 'feedback-1' }, 201);
			}
		});
		await page.goto('/feedback');
		await page.getByRole('textbox', { name: 'Твоё сообщение' }).fill('Спасибо');
		await page.getByRole('button', { name: 'Отправить сообщение' }).click();
		await expect.poll(() => attempts.length).toBeGreaterThan(0);
		const first = attempts[0];
		expect(first).toEqual({ owner, body: { text: 'Спасибо', feedback_id: expect.any(String) } });
		const beforeReload = attempts.length;
		await page.evaluate(() => window.dispatchEvent(new Event('offline')));
		reconnect = true;
		await page.reload();
		await expect.poll(() => attempts.slice(beforeReload)).toEqual([first]);
	});

	test('an online-only switch explains itself offline instead of saving', async ({ page, api }) => {
		let patched = false;
		api.use({
			...loggedInAs(),
			'GET /notifications/unread-count': json<UnreadNotificationsCountOutput>({ count: 1 }),
			'GET /schedule': json({ current_event_id: null, entries: [] }),
			'PATCH /me/settings': () => {
				patched = true;
				return json({});
			}
		});
		await page.goto('/schedule');
		await page.getByRole('button', { name: 'Настроить уведомления' }).click();
		const allAnnouncements = page.getByRole('switch', { name: 'Все анонсы', exact: true });
		await expect(allAnnouncements).toBeChecked();
		await expect(
			page.getByRole('link', { name: 'Открыть уведомления, непрочитанных: 1' })
		).toBeVisible();

		api.use({ 'GET /debug/health': (route) => route.abort() });
		await page.evaluate(() => window.dispatchEvent(new Event('offline')));
		await expect(allAnnouncements).toHaveAttribute('aria-disabled', 'true');

		await allAnnouncements.focus();
		await page.keyboard.press('Space');

		await expect(page.getByText('Доступно только онлайн', { exact: true })).toBeVisible();
		await expect(allAnnouncements).toBeChecked();
		expect(patched).toBe(false);
	});

	test('a cold start with no saved identity shows the offline state, not login', async ({
		page,
		api
	}) => {
		api.use({
			'GET /me': (route) => route.abort(),
			'GET /debug/health': (route) => route.abort()
		});
		await page.goto('/notifications');

		await expect(page.getByRole('main').getByText('Нет связи с сервером')).toBeVisible({
			timeout: 10_000
		});
		await expect(page).toHaveURL('/notifications');
	});

	test('a pending offline logout outlives a cache that still holds the user', async ({
		page,
		api
	}) => {
		api.use({ ...loggedInAs(), 'POST /auth/logout': json({}), 'POST /feedback': json({}, 201) });
		await page.goto('/feedback');
		const field = page.getByRole('textbox', { name: 'Твоё сообщение' });
		await expect(field).toBeVisible();
		await expect.poll(() => savedCache(page)).toContain('listUserNotifications');
		await api.goOffline(page);
		await expect(page.getByRole('status').getByText('Нет связи с сервером')).toBeAttached();
		await field.fill('Спасибо');
		await page.getByRole('button', { name: 'Отправить сообщение' }).click();
		await expect(page.getByText('Отправим, когда появится связь')).toBeVisible();

		await expect.poll(() => savedCache(page)).toContain('submitFeedback');

		await page.evaluate(() => localStorage.setItem('fanfan:pending-logout', '1'));
		api.reconnect();
		await page.goto('/notifications');
		await expect(page).toHaveURL(/\/login\?next=%2Fnotifications$/);
		await expect.poll(() => api.countCalls('POST /auth/logout')).toBeGreaterThan(0);
		expect(api.countCalls('POST /feedback')).toBe(0);
	});
});
