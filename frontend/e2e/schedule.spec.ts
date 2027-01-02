import AxeBuilder from '@axe-core/playwright';
import assert from 'node:assert/strict';

import type {
	CurrentUserResponse,
	ScheduleChangeFullResponse,
	ScheduleResponse,
	SubscriptionFullResponse
} from '../src/lib/api/generated/index.js';

import { guestApi, readSavedCache } from './api';
import { expect, test } from './browser';
import { visitor } from './data';

const organizer: CurrentUserResponse = {
	...visitor,
	role: 'organizer',
	permissions: ['*']
};

function scheduleWithEvents(eventCount: number): ScheduleResponse['entries'] {
	return [
		{ type: 'block_start', id: 'block-1', title: 'Блок 1' },
		...Array.from({ length: eventCount }, (_, index) => {
			const number = index + 1;
			return {
				type: 'event' as const,
				id: `event-${number}`,
				number,
				title: `Выступление ${number}`,
				durationSeconds: 180,
				isSkipped: false,
				nominationTitle: 'Одиночное дефиле',
				position: number
			};
		})
	];
}

const schedule = scheduleWithEvents(2);

test.beforeEach(async ({ page }) => {
	await guestApi(page);
});

test.describe('schedule', () => {
	test('shows the programme while identity loads, opens schedule changes and returns via Back with filters intact', async ({
		page
	}) => {
		const identity = Promise.withResolvers<undefined>();
		let reverted = false;
		const change: ScheduleChangeFullResponse = {
			id: 'change-1',
			type: 'set_as_current',
			origin: 'user',
			createdAt: '2027-04-01T08:00:00Z',
			nextEventChanged: true,
			mailingId: null,
			user: { id: organizer.id, username: organizer.username },
			changedEvent: { id: 'event-1', type: 'event', number: 1, title: 'Выступление 1' },
			relatedEntry: null
		};

		await page.route('**/api/schedule', (route) =>
			route.fulfill({ json: { currentEventId: null, entries: schedule } })
		);
		await page.route('**/api/schedule/subscriptions', (route) =>
			route.fulfill({ json: { subscriptions: [] } })
		);
		await page.route('**/api/schedule/changes*', (route) =>
			route.fulfill({
				json: { scheduleChanges: reverted ? [] : [change], nextCursor: null }
			})
		);
		await page.route('**/api/schedule/changes/change-1', (route) => {
			expect(route.request().method()).toBe('DELETE');
			reverted = true;
			return route.fulfill({ status: 204 });
		});

		let subscriptionCalls = 0;
		await page.route('**/api/schedule/subscriptions', (route) => {
			subscriptionCalls++;
			return route.fulfill({ json: { subscriptions: [] } });
		});

		await page.route('**/api/me', async (route) => {
			await identity.promise;
			await route.fulfill({ json: organizer });
		});

		const scheduleResponse = page.waitForResponse('**/api/schedule');
		const changesLink = page.getByRole('link', { name: 'Изменения программы' });
		try {
			await page.goto('/schedule', { waitUntil: 'commit' });
			await scheduleResponse;
			await expect(page.getByRole('heading', { name: 'Выступление 1' })).toBeVisible();
			await expect(changesLink).toHaveCount(0);
			expect(subscriptionCalls).toBe(0);
		} finally {
			identity.resolve(undefined);
		}

		await page.screenshot({ path: test.info().outputPath('programme.png') });
		await expect(changesLink).toHaveAttribute('href', '/schedule/changes');

		await page.getByRole('searchbox', { name: 'Поиск по программе' }).fill('Выступление 2');
		await expect(page).toHaveURL(
			'/schedule?q=%D0%92%D1%8B%D1%81%D1%82%D1%83%D0%BF%D0%BB%D0%B5%D0%BD%D0%B8%D0%B5+2'
		);

		await changesLink.click();
		await expect(page).toHaveURL('/schedule/changes');
		await expect(
			page.getByRole('heading', { level: 1, name: 'Изменения программы' })
		).toBeVisible();
		await expect(page.getByText('#1 Выступление 1')).toBeVisible();

		await page.screenshot({ path: test.info().outputPath('changes.png') });
		const axe = await new AxeBuilder({ page })
			.withTags(['wcag2a', 'wcag2aa', 'wcag21a', 'wcag21aa', 'wcag22aa'])
			.analyze();
		expect(axe.violations).toEqual([]);

		await page.getByRole('button', { name: 'Отменить' }).click();
		await expect(page.getByText('Изменение отменено')).toBeVisible();
		await expect(page.getByText('Изменений пока нет')).toBeVisible();

		await page.getByRole('link', { name: 'Назад к программе' }).click();
		await expect(page).toHaveURL(
			'/schedule?q=%D0%92%D1%8B%D1%81%D1%82%D1%83%D0%BF%D0%BB%D0%B5%D0%BD%D0%B8%D0%B5+2'
		);
		await expect(page.getByRole('searchbox', { name: 'Поиск по программе' })).toHaveValue(
			'Выступление 2'
		);
	});

	test('jumps to the current event when a search hides it and aligns with the dock', async ({
		page
	}) => {
		await page.route('**/api/schedule', (route) =>
			route.fulfill({ json: { currentEventId: 'event-1', entries: schedule } })
		);
		await page.goto('/schedule');

		const search = page.getByRole('searchbox', { name: 'Поиск по программе' });
		const currentEvent = page.getByRole('heading', { name: 'Выступление 1', exact: true });
		const jump = page.getByRole('button', {
			name: /Сейчас на сцене.*Выступление 1/
		});

		await expect(currentEvent).toBeInViewport();
		await expect(jump).toBeInViewport({ ratio: 1 });
		await search.fill('Выступление 2');
		await expect(currentEvent).toHaveCount(0);

		const dock = page.getByRole('navigation', { name: 'Разделы' }).locator(':scope > div');
		await expect
			.poll(async () => {
				const barBounds = await jump.boundingBox();
				const dockBounds = await dock.boundingBox();
				assert(barBounds && dockBounds, 'The live bar and dock must be visible');
				return {
					gap: Math.round(dockBounds.y - barBounds.y - barBounds.height),
					left: Math.round(barBounds.x - dockBounds.x),
					width: Math.round(barBounds.width - dockBounds.width)
				};
			})
			.toEqual({ gap: 8, left: 0, width: 0 });

		await jump.click();
		await expect(search).toHaveValue('');
		await expect(currentEvent).toBeInViewport();
		await expect(jump).toBeInViewport({ ratio: 1 });
	});

	test('scrolls to the current event when its row is off-screen', async ({ page }) => {
		await page.route('**/api/schedule', (route) =>
			route.fulfill({
				json: { currentEventId: 'event-12', entries: scheduleWithEvents(16) }
			})
		);
		await page.goto('/schedule');

		const currentEvent = page.getByRole('heading', { name: 'Выступление 12', exact: true });
		const jump = page.getByRole('button', {
			name: /Сейчас на сцене.*Выступление 12/
		});

		await expect(currentEvent).toBeAttached();
		await expect(currentEvent).not.toBeInViewport();
		await expect(jump).toBeInViewport({ ratio: 1 });

		const bounds = await jump.boundingBox();
		assert(bounds, 'The current-event jump button has no bounding box');
		await page.touchscreen.tap(bounds.x + bounds.width / 2, bounds.y + bounds.height / 2);
		await expect(currentEvent).toBeInViewport();
		await expect(jump).toBeInViewport({ ratio: 1 });
	});

	test('keeps scope selected, toggles announcements online and explains offline switches', async ({
		page
	}) => {
		let reachable = true;
		let patched: unknown;
		await page.route('**/api/debug/health', (route) =>
			reachable ? route.fulfill({ json: { status: 'healthy' } }) : route.abort()
		);
		await page.route('**/api/me', (route) => route.fulfill({ json: visitor }));
		await page.route('**/api/schedule', (route) =>
			route.fulfill({ json: { currentEventId: null, entries: schedule } })
		);
		await page.route('**/api/schedule/subscriptions', (route) =>
			route.fulfill({
				json: {
					subscriptions: [
						{
							id: 'subscription-1',
							leadMinutes: 10,
							event: { id: 'event-1', number: 1, title: 'Выступление 1', position: 1 }
						}
					]
				}
			})
		);
		await page.route('**/api/me/settings', (route) => {
			patched = route.request().postDataJSON() as unknown;
			return route.fulfill({ json: {} });
		});

		await page.goto('/schedule');

		const all = page.getByRole('radio', { name: 'Все' });
		const subscribed = page.getByRole('radio', { name: 'Мои подписки' });

		await subscribed.click();
		await expect(subscribed).toBeChecked();
		await expect(page.getByText('Выступление 2')).toBeHidden();

		await subscribed.click();
		await expect(subscribed).toBeChecked();
		await expect(all).not.toBeChecked();

		await page.getByRole('button', { name: 'Настроить уведомления' }).click();
		const allAnnouncements = page.getByRole('switch', { name: 'Все анонсы', exact: true });
		await expect(allAnnouncements).toBeChecked();

		await page.getByText('Все анонсы', { exact: true }).click();
		await expect(allAnnouncements).not.toBeChecked();
		await expect.poll(() => patched).toEqual({ receiveAllAnnouncements: false });

		reachable = false;
		await page.evaluate(() => window.dispatchEvent(new Event('offline')));
		await expect(allAnnouncements).toHaveAttribute('aria-disabled', 'true');
		await allAnnouncements.focus();
		await page.keyboard.press('Space');
		await expect(page.getByText('Доступно только онлайн', { exact: true })).toBeVisible();
	});

	test('reads cached programme offline, queues subscribe and unsubscribe and converges on reconnect', async ({
		page
	}) => {
		let reachable = true;
		let subscriptions: SubscriptionFullResponse[] = [
			{
				id: 'sub-1',
				leadMinutes: 10,
				event: { id: 'event-1', number: 1, title: 'Выступление 1', position: 1 }
			}
		];
		const mutations: string[] = [];

		await page.route('**/api/debug/health', (route) =>
			reachable ? route.fulfill({ json: { status: 'healthy' } }) : route.abort()
		);
		await page.route('**/api/me', (route) =>
			reachable ? route.fulfill({ json: visitor }) : route.abort()
		);
		await page.route('**/api/schedule', (route) =>
			reachable
				? route.fulfill({ json: { currentEventId: null, entries: schedule } })
				: route.abort()
		);
		await page.route('**/api/schedule/subscriptions', (route) => {
			if (!reachable) return route.abort();
			if (route.request().method() === 'POST') {
				const body = route.request().postDataJSON() as { eventId: string; leadMinutes: number };
				mutations.push(`subscribe:${body.eventId}:${body.leadMinutes}`);
				subscriptions = [
					...subscriptions,
					{
						id: 'sub-2',
						leadMinutes: body.leadMinutes,
						event: { id: 'event-2', number: 2, title: 'Выступление 2', position: 2 }
					}
				];
				return route.fulfill({ status: 201, json: { id: 'sub-2' } });
			}
			return route.fulfill({ json: { subscriptions } });
		});
		await page.route('**/api/schedule/subscriptions/sub-1', (route) => {
			if (!reachable) return route.abort();
			mutations.push('unsubscribe:sub-1');
			subscriptions = subscriptions.filter((item) => item.id !== 'sub-1');
			return route.fulfill({ status: 204 });
		});

		await page.goto('/schedule');
		await expect(page.getByText('Напомним примерно за 10 минут')).toBeVisible();
		await expect.poll(() => readSavedCache(page)).toContain('Выступление 1');
		await expect.poll(() => readSavedCache(page)).toContain('sub-1');

		// Reload offline: programme and existing subscription load from IndexedDB.
		reachable = false;
		await page.evaluate(() => window.dispatchEvent(new Event('offline')));
		await expect(page.getByText('Нет интернета')).toBeVisible();
		await page.reload();
		await page.evaluate(() => window.dispatchEvent(new Event('offline')));

		await expect(page.getByRole('heading', { name: 'Выступление 1' })).toBeVisible();
		await expect(page.getByRole('heading', { name: 'Выступление 2' })).toBeVisible();
		await expect(page.getByText(/Обновлено/)).toBeVisible();

		// Queue subscribe on event-2 offline.
		const event2Row = page.locator('[data-event-id="event-2"]');
		await event2Row.getByRole('button', { name: 'Подписаться' }).click();
		const subscribeDialog = page.getByRole('dialog', { name: 'Подписка на уведомления' });
		await subscribeDialog.getByRole('radio', { name: '30 мин' }).click();
		await subscribeDialog.getByRole('button', { name: 'Подписаться' }).click();

		await expect(page.getByText('Подпишем, когда появится связь')).toBeVisible();
		await expect(event2Row.getByText('Напомним примерно за 30 минут')).toBeVisible();
		await expect(event2Row.getByText('Ждёт связи')).toBeVisible();

		// Queue unsubscribe on event-1 offline.
		const event1Row = page.locator('[data-event-id="event-1"]');
		await event1Row.getByRole('button', { name: 'Отписаться' }).click();
		const unsubscribeDialog = page.getByRole('alertdialog', { name: 'Отписка от уведомлений' });
		await unsubscribeDialog.getByRole('button', { name: 'Отписаться' }).click();

		await expect(page.getByText('Отпишем, когда появится связь')).toBeVisible();
		await expect(event1Row.getByText('Напомним примерно за 10 минут')).toHaveCount(0);
		await expect(page.getByText('2 действия ждут отправки')).toBeVisible();
		expect(mutations).toEqual([]);

		// Reconnect and verify both queued mutations replay and converge.
		reachable = true;
		await page.evaluate(() => window.dispatchEvent(new Event('online')));

		await expect
			.poll(() => [...mutations].sort(), { timeout: 10000 })
			.toEqual(['subscribe:event-2:30', 'unsubscribe:sub-1']);
		await expect(event2Row.getByText('Ждёт связи')).toHaveCount(0);
		await expect(event2Row.getByText('Напомним примерно за 30 минут')).toBeVisible();
		await expect(event2Row.getByRole('button', { name: 'Отписаться' })).toHaveAttribute(
			'aria-pressed',
			'true'
		);
		await expect(event1Row.getByRole('button', { name: 'Подписаться' })).toHaveAttribute(
			'aria-pressed',
			'false'
		);
	});
});
