import type {
	ListUserNotificationsResponse,
	NotificationResponse,
	UnreadNotificationsCountResponse
} from '../../src/lib/api/generated/types.gen';

import { emitSse, expect, json, loggedInAs, problem, test } from '../fixtures';

const UNREAD: NotificationResponse = {
	id: '01890000-0000-7000-8000-0000000000e1',
	title: 'Скоро твоё событие',
	body: 'Косплей-дефиле начнётся через 15 минут на главной сцене.',
	type: 'schedule_change',
	path: '/schedule',
	mailingId: null,
	createdAt: new Date().toISOString(),
	seenAt: null
};

test.describe('notifications', { tag: '@critical' }, () => {
	test('renders the feed and marks loaded items read on open', async ({ page, api }) => {
		api.use(loggedInAs());
		api.use({
			'GET /notifications': json<ListUserNotificationsResponse>({
				nextCursor: null,
				notifications: [
					UNREAD,
					{
						...UNREAD,
						id: '01890000-0000-7000-8000-0000000000e2',
						title: 'Уже прочитано',
						body: 'Вчерашний анонс',
						seenAt: UNREAD.createdAt
					}
				]
			}),
			'POST /notifications/mark-read': json({})
		});

		const marked = page.waitForRequest('**/notifications/mark-read');
		await page.goto('/notifications');

		const item = page.getByRole('listitem').filter({ hasText: 'Скоро твоё событие' });
		await expect(item).toBeVisible();
		await expect(page.getByText(UNREAD.body)).toBeVisible();

		expect((await marked).postDataJSON()).toEqual({ notificationIds: [UNREAD.id] });
		expect(api.countCalls('POST /notifications/mark-read')).toBe(1);

		await expect(item.getByRole('link', { name: 'Новое: Скоро твоё событие' })).toBeVisible();
		await expect(page.getByText('Новых: 1')).toBeVisible();
	});

	test('offers mark-all when unread items sit beyond the loaded page', async ({ page, api }) => {
		let unreadCount = 30;
		api.use(loggedInAs());
		api.use({
			'GET /notifications': json<ListUserNotificationsResponse>({
				nextCursor: null,
				notifications: [UNREAD]
			}),
			'POST /notifications/mark-read': json({}),
			'GET /notifications/unread-count': () =>
				json<UnreadNotificationsCountResponse>({ count: unreadCount }),
			'POST /notifications/mark-all-read': () => {
				unreadCount = 0;
				return json({});
			}
		});

		await page.goto('/notifications');

		const markAll = page.getByRole('button', { name: 'Прочитать все' });
		await markAll.click();

		await expect(markAll).toBeHidden();
		expect(api.countCalls('POST /notifications/mark-all-read')).toBe(1);
	});

	test(
		'returns to login with the current destination when the session expires',
		{ tag: '@webkit' },
		async ({ page, api }) => {
			const destination = '/notifications?from=profile';
			const expired = problem('USER_NOT_AUTHENTICATED', 401);
			api.use({
				...loggedInAs(),
				'GET /notifications': json<ListUserNotificationsResponse>({
					nextCursor: null,
					notifications: [{ ...UNREAD, seenAt: UNREAD.createdAt }]
				}),
				'GET /notifications/unread-count': json<UnreadNotificationsCountResponse>({ count: 30 }),
				'POST /notifications/mark-all-read': () => {
					api.use({ 'GET /me': expired });
					return expired;
				}
			});
			await page.goto(destination);

			const markAll = page.getByRole('button', { name: 'Прочитать все' });
			await expect(markAll).toBeVisible();
			await Promise.all([
				page.waitForResponse(
					(response) => new URL(response.url()).pathname === '/api/me' && response.status() === 401
				),
				markAll.click()
			]);

			await expect(page).toHaveURL(`/login?next=${encodeURIComponent(destination)}`);
			await expect(page.getByRole('button', { name: 'Войти по почте' })).toBeVisible();
		}
	);

	test('does not link an organizer mailing back to the feed it sits in', async ({ page, api }) => {
		api.use(loggedInAs());
		api.use({
			'GET /notifications': json<ListUserNotificationsResponse>({
				nextCursor: null,
				notifications: [
					{
						...UNREAD,
						id: '01890000-0000-7000-8000-0000000000e2',
						title: 'Рассылка от организаторов',
						body: 'Гардероб работает до 21:00. <a href="https://example.com/map">Схема</a>',
						type: 'broadcast',
						path: '/notifications',
						seenAt: new Date().toISOString()
					}
				]
			})
		});

		await page.goto('/notifications');

		const item = page.getByRole('listitem').filter({ hasText: 'Рассылка от организаторов' });
		await expect(item).toBeVisible();
		await expect(item.getByRole('link')).toHaveCount(1);
		await expect(item.getByRole('link', { name: 'Схема' })).toBeVisible();
	});

	test(
		'the bell opens the feed on every screen size',
		{ tag: ['@desktop', '@webkit'] },
		async ({ page, api }) => {
			api.use(loggedInAs());
			api.use({
				'GET /notifications/unread-count': json<UnreadNotificationsCountResponse>({ count: 3 })
			});

			await page.goto('/');
			await page.getByRole('link', { name: 'Открыть уведомления, непрочитанных: 3' }).click();

			await expect(page).toHaveURL(/\/notifications$/);
		}
	);

	test('pages by cursor and refetches later pages from the fresh first page', async ({
		page,
		api
	}) => {
		const seenAt = new Date().toISOString();
		const first: NotificationResponse = { ...UNREAD, seenAt };
		const older: NotificationResponse = {
			...UNREAD,
			id: '01890000-0000-7000-8000-0000000000e3',
			title: 'Со второй страницы',
			seenAt
		};
		const newest: NotificationResponse = {
			...UNREAD,
			id: '01890000-0000-7000-8000-0000000000e4',
			title: 'Только что пришло',
			seenAt
		};
		let firstPage = [first];
		let firstPageCursor = 'cursor-after-first';
		const requests: URLSearchParams[] = [];
		api.use(loggedInAs());
		api.use({
			'GET /notifications': (route) => {
				const params = new URL(route.request().url()).searchParams;
				requests.push(params);
				if (params.get('cursor') === null) {
					return json<ListUserNotificationsResponse>({
						nextCursor: firstPageCursor,
						notifications: firstPage
					});
				}
				return json<ListUserNotificationsResponse>({ nextCursor: null, notifications: [older] });
			}
		});
		const item = (title: string) => page.getByRole('listitem').filter({ hasText: title });

		await page.goto('/notifications');
		await expect(item(first.title)).toBeVisible();
		const loadMore = page.getByRole('button', { name: 'Показать ещё' });
		await loadMore.click();

		await expect(item(older.title)).toBeVisible();
		await expect(loadMore).toBeHidden();
		expect(requests.map((params) => [params.get('limit'), params.get('cursor')])).toEqual([
			['20', null],
			['20', 'cursor-after-first']
		]);

		firstPage = [newest, first];
		firstPageCursor = 'cursor-after-refetch';
		await emitSse(page, 'notification_created', newest);

		await expect(item(newest.title)).toBeVisible();
		await expect.poll(() => requests.at(-1)?.get('cursor')).toBe('cursor-after-refetch');
		await expect(item(older.title)).toHaveCount(1);

		firstPage = [first];
		await emitSse(page, 'notifications_updated', {});
		await expect(item(newest.title)).toHaveCount(0);
		await expect(item(first.title)).toBeVisible();
	});

	test('shows the empty state when there are no notifications', async ({ page, api }) => {
		api.use(loggedInAs());
		await page.goto('/notifications');

		await expect(page.getByText('Уведомлений пока нет')).toBeVisible();
		await expect(page.getByRole('link', { name: 'Настроить уведомления' })).toHaveAttribute(
			'href',
			'/profile/notifications'
		);
		expect(api.countCalls('POST /notifications/mark-read')).toBe(0);
	});
});
