import { guestApi } from './api';
import { expect, test } from './browser';
import { config, visitor } from './data';
import { inspect } from './inspect';

test.beforeEach(async ({ page }) => {
	await guestApi(page);
	await page.route('**/api/me', (r) => r.fulfill({ json: visitor }));
});

test('enrolls this browser, checks its subscription, sends a test and disables push', async ({
	page
}) => {
	await page.route('**/api/config', (r) =>
		r.fulfill({
			json: {
				...config,
				deployment: {
					...config.deployment,
					notifications: { ...config.deployment.notifications, vapidPublicKey: 'AQID' }
				}
			}
		})
	);
	const endpoint = 'https://push.example/device';
	await page.addInitScript((endpoint) => {
		let active = false;
		const sub = {
			endpoint,
			toJSON: () => ({ endpoint, keys: { auth: 'secret', p256dh: 'public' } }),
			unsubscribe: () => {
				active = false;
				return Promise.resolve(true);
			}
		};
		const registration = Object.assign(new EventTarget(), {
			pushManager: {
				getSubscription: () => Promise.resolve(active ? sub : null),
				subscribe: ({ applicationServerKey }: PushSubscriptionOptionsInit) => {
					if (applicationServerKey !== 'AQID') throw new Error('Unexpected application server key');
					active = true;
					return Promise.resolve(sub);
				}
			}
		});
		Object.defineProperty(navigator, 'serviceWorker', {
			configurable: true,
			value: Object.assign(new EventTarget(), {
				ready: Promise.resolve(registration),
				register: () => Promise.resolve(registration),
				getRegistration: () => Promise.resolve(registration)
			})
		});
		function PushManagerStub() {}
		Object.defineProperty(window, 'PushManager', { value: PushManagerStub, configurable: true });
		Object.defineProperty(window, 'Notification', {
			value: { permission: 'default', requestPermission: () => Promise.resolve('granted') },
			configurable: true
		});
	}, endpoint);
	let registered = false;
	await page.route('**/api/push-subscriptions', (r) => {
		expect(r.request().postDataJSON()).toEqual({ endpoint, auth: 'secret', p256dh: 'public' });
		registered = true;
		return r.fulfill({ status: 204 });
	});
	await page.route('**/api/push-subscriptions/lookup', (r) =>
		r.fulfill({ json: { subscribed: registered } })
	);
	await page.route('**/api/push-subscriptions/remove', (r) => {
		expect(r.request().postDataJSON()).toEqual({ endpoint });
		registered = false;
		return r.fulfill({ status: 204 });
	});
	await page.goto('/profile/notifications');
	const toggle = page.getByRole('switch', { name: 'На этом устройстве' });
	await toggle.click();
	await expect(toggle).toBeChecked();
	expect(registered).toBe(true);
	await inspect(page, 'settings');
	await page.getByRole('button', { name: 'Проверить уведомления' }).click();
	await expect(page.getByText(/Тест отправлен/)).toBeVisible();
	await page.getByRole('link', { name: 'Назад в профиль' }).click();
	await page.getByRole('link', { name: /Уведомления Включены/ }).click();
	await expect(toggle).toBeChecked();
	await toggle.click();
	await expect(toggle).not.toBeChecked();
	expect(registered).toBe(false);
});

test('an event updates the bell, opening the feed marks loaded messages and preserves their destination', async ({
	page
}) => {
	const note = {
		id: 'a',
		title: 'Скоро твоё событие',
		body: [
			'До начала <b>15 минут</b> &amp; ещё немного',
			'<a href="https://example.org/program" onclick="return false">Программа дня</a>',
			'<a href="javascript:void(0)">Без ссылки</a><img alt="Картинка" src="/ignored">'
		].join('\n'),
		type: 'schedule_change',
		path: '/schedule?q=42',
		seenAt: null,
		createdAt: new Date().toISOString(),
		mailingId: null
	};
	let count = 1;
	const marked: string[] = [];
	await page.route('**/api/notifications/unread-count', (r) => r.fulfill({ json: { count } }));
	await page.route('**/api/notifications?*', (r) =>
		r.fulfill({ json: { notifications: count ? [note] : [], nextCursor: null } })
	);
	await page.route('**/api/notifications/mark-read', (r) => {
		const body = r.request().postDataJSON() as { notificationIds: string[] };
		marked.push(...body.notificationIds);
		count = 1;
		return r.fulfill({ status: 204 });
	});
	await page.route('**/api/notifications/mark-all-read', (r) => {
		count = 0;
		return r.fulfill({ status: 204 });
	});
	await page.route('**/api/schedule', (r) =>
		r.fulfill({ json: { currentEventId: null, entries: [] } })
	);
	await page.addInitScript(() => {
		class Stream extends EventTarget {
			constructor() {
				super();
				Object.assign(window, { stream: this });
			}
			close() {}
		}
		Object.defineProperty(window, 'EventSource', { value: Stream });
	});
	await page.goto('/profile');
	await expect(page.getByRole('link', { name: /непрочитанных: 1/ })).toBeVisible();
	count = 2;
	await page.evaluate((note) => {
		const stream = Reflect.get(window, 'stream') as EventTarget;
		stream.dispatchEvent(
			new MessageEvent('connection_established', {
				data: JSON.stringify({
					serverTime: new Date().toISOString(),
					authenticated: true,
					connectionId: 'test'
				})
			})
		);
		stream.dispatchEvent(new MessageEvent('notification_created', { data: JSON.stringify(note) }));
	}, note);
	await page.getByRole('link', { name: /непрочитанных: 2/ }).click();
	await expect(page.getByRole('link', { name: note.title })).toBeVisible();
	await expect.poll(() => marked).toEqual(['a']);
	const message = page.getByRole('article');
	await expect(message.getByText('15 минут', { exact: true })).toHaveCSS('font-weight', '700');
	await expect(message).toContainText('До начала 15 минут & ещё немного');
	const programme = message.getByRole('link', { name: 'Программа дня' });
	await expect(programme).toHaveAttribute('href', 'https://example.org/program');
	await expect(programme).not.toHaveAttribute('onclick');
	await programme.click({ trial: true });
	await expect(message.getByText('Без ссылки')).toBeVisible();
	await expect(message.getByRole('link', { name: 'Без ссылки' })).toHaveCount(0);
	await expect(message.getByRole('img')).toHaveCount(0);
	await inspect(page, 'feed');
	await page.getByRole('button', { name: 'Прочитать все' }).click();
	await expect.poll(() => count).toBe(0);
	await page.getByRole('link', { name: note.title }).click();
	await expect(page).toHaveURL('/schedule?q=42');
	await expect(page.getByRole('link', { name: 'Открыть уведомления', exact: true })).toBeVisible();
});
