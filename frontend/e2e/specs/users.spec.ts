import type {
	ListUsersResponse,
	UserDetailsResponse,
	UserListItemResponse
} from '../../src/lib/api/generated/types.gen';

import { expect, json, organizer, test } from '../fixtures';

const ANNA: UserListItemResponse = {
	id: '01890000-0000-7000-8000-0000000000a1',
	username: 'ХитрыйЕнот42',
	role: 'participant',
	email: 'anna@example.com',
	avatarSeed: 'annaSeed0001',
	ticketBarcode: 'FAN-ABC123',
	createdAt: '2026-10-10T12:00:00Z'
};

const BORIS: UserListItemResponse = {
	id: '01890000-0000-7000-8000-0000000000b2',
	username: 'ТихийРонин64',
	role: 'visitor',
	email: null,
	avatarSeed: 'borisSeed001',
	ticketBarcode: null,
	createdAt: '2026-10-09T12:00:00Z'
};

const ANNA_DETAILS: UserDetailsResponse = {
	...ANNA,
	socialLinks: [],
	permissions: ['feedback:read']
};

test.describe('organizer user directory', () => {
	test('filters the list through the URL and loads more', async ({ page, api }) => {
		const listRequests: URLSearchParams[] = [];
		api.use({
			...organizer(),
			'GET /users': (route) => {
				const params = new URL(route.request().url()).searchParams;
				listRequests.push(params);
				if (params.get('role') === 'participant') {
					return json<ListUsersResponse>({ users: [ANNA], total: 1, nextCursor: null });
				}
				if (params.get('cursor') === 'next') {
					return json<ListUsersResponse>({ users: [BORIS], total: 2, nextCursor: null });
				}
				return json<ListUsersResponse>({ users: [ANNA], total: 2, nextCursor: 'next' });
			},
			[`GET /users/${ANNA.id}`]: json<UserDetailsResponse>(ANNA_DETAILS),
			[`GET /users/${BORIS.id}`]: json<UserDetailsResponse>({
				...BORIS,
				socialLinks: [],
				permissions: []
			})
		});
		await page.goto('/tools/users');

		await expect(page.getByRole('link', { name: /ХитрыйЕнот42/ })).toBeVisible();
		await page.getByRole('button', { name: 'Показать ещё' }).click();
		const boris = page.getByRole('link', { name: /ТихийРонин64/ });
		await expect(boris).toBeFocused();
		await expect(boris).not.toHaveAttribute('tabindex');

		await page.getByRole('combobox', { name: 'Роль' }).click();
		await page.getByRole('option', { name: 'Участник' }).click();

		await expect(page).toHaveURL(/role=participant/);
		await expect(page.getByRole('main').getByRole('status')).toHaveText('1 пользователь');
		await expect(page.getByRole('link', { name: /ТихийРонин64/ })).toBeHidden();
		expect(listRequests.at(-1)?.get('role')).toBe('participant');
	});

	test('cancels a queued search when opening a user card', async ({ page, api }) => {
		const userPath = `/tools/users/${ANNA.id}`;
		const releaseCard = Promise.withResolvers<undefined>();
		const searches: string[] = [];
		api.use({
			...organizer(),
			'GET /users': (route) => {
				const search = new URL(route.request().url()).searchParams.get('q');
				if (search) searches.push(search);
				return json<ListUsersResponse>({ users: [ANNA], total: 1, nextCursor: null });
			},
			[`GET /users/${ANNA.id}`]: async () => {
				await releaseCard.promise;
				return json<UserDetailsResponse>(ANNA_DETAILS);
			}
		});
		const now = Date.now();
		await page.clock.install({ time: now });
		await page.goto('/tools/users');
		const card = page.getByRole('link', { name: /ХитрыйЕнот42/ });
		await expect(card).toBeVisible();
		await page.clock.pauseAt(now + 60_000);

		try {
			await page.getByRole('searchbox', { name: 'Поиск пользователей' }).fill('Енот');
			await Promise.all([page.waitForRequest(`**/api/users/${ANNA.id}`), card.click()]);

			// Keep the directory mounted through the debounce deadline while the card loads.
			await page.clock.runFor(300);
		} finally {
			releaseCard.resolve(undefined);
			await page.clock.resume();
		}

		await expect(page).toHaveURL(userPath);
		await expect(page.getByRole('button', { name: 'Отвязать билет' })).toBeVisible();
		expect(searches).toEqual([]);
	});

	test('keeps a queued search when changing the role filter', async ({ page, api }) => {
		api.use({
			...organizer(),
			'GET /users': json<ListUsersResponse>({ users: [ANNA], total: 1, nextCursor: null }),
			[`GET /users/${ANNA.id}`]: json<UserDetailsResponse>(ANNA_DETAILS)
		});
		const now = Date.now();
		await page.clock.install({ time: now });
		await page.goto('/tools/users');
		await expect(page.getByRole('link', { name: /ХитрыйЕнот42/ })).toBeVisible();
		await page.clock.pauseAt(now + 60_000);

		await page.getByRole('searchbox', { name: 'Поиск пользователей' }).fill('Енот');
		await page.getByRole('combobox', { name: 'Роль' }).click();
		await page.getByRole('option', { name: 'Участник' }).click();
		await expect(page).toHaveURL('/tools/users?role=participant');

		await page.clock.runFor(300);
		await page.clock.resume();
		await expect(page).toHaveURL(`/tools/users?q=${encodeURIComponent('Енот')}&role=participant`);
	});

	test('a superuser grants a permission from the user card', async ({ page, api }) => {
		let details = ANNA_DETAILS;
		let grants = 0;
		api.use({
			...organizer(),
			[`GET /users/${ANNA.id}`]: () => json<UserDetailsResponse>(details),
			[`PUT /users/${ANNA.id}/permissions/users%3Aread`]: () => {
				grants += 1;
				details = { ...details, permissions: [...details.permissions, 'users:read'] };
				return { status: 204, body: '' };
			}
		});
		await page.goto(`/tools/users/${ANNA.id}`);

		const usersRead = page.getByRole('switch', { name: 'Просмотр пользователей' });
		await expect(usersRead).not.toBeChecked();
		await usersRead.click();

		await expect(usersRead).toBeChecked();
		expect(grants).toBe(1);
	});

	test('an organizer unlinks a ticket and is told the role stays', async ({ page, api }) => {
		let details = ANNA_DETAILS;
		api.use({
			...organizer(),
			[`GET /users/${ANNA.id}`]: () => json<UserDetailsResponse>(details),
			[`DELETE /users/${ANNA.id}/ticket`]: () => {
				details = { ...details, ticketBarcode: null };
				return { status: 204, body: '' };
			}
		});
		await page.goto(`/tools/users/${ANNA.id}`);

		await page.getByRole('button', { name: 'Отвязать билет' }).click();
		const dialog = page.getByRole('alertdialog');
		await dialog.getByRole('button', { name: 'Отвязать' }).click();
		await expect(dialog).toBeHidden();

		await expect(
			page.getByText(
				'Билет отвязан, голоса удалены. Роль не менялась — если нужно, смени её вручную.'
			)
		).toBeVisible();
		await expect(page.getByRole('button', { name: 'Отвязать билет' })).toBeHidden();
	});
});
