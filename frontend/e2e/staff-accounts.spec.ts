import { expect, test } from './browser';
import { inspect } from './inspect';
import { staffApi } from './staff';

const profile = {
	id: '22222222-2222-4222-8222-222222222222',
	username: 'Полина',
	role: 'visitor',
	avatarSeed: 'sample',
	email: null,
	ticketBarcode: '1234567890123456',
	createdAt: '2026-10-10T12:00:00Z',
	permissions: [] as string[],
	socialLinks: []
};

test('filters and pages users, changes access and confirms unlinking', async ({ page }) => {
	await staffApi(page);
	const person = { ...profile };
	await page.route(/\/api\/users\?/, (r) => {
		const params = new URL(r.request().url()).searchParams;
		const more = params.get('cursor') === 'more';
		return r.fulfill({
			json: {
				users: [more ? person : { ...profile, id: '1', username: 'Маша' }],
				total: 2,
				nextCursor: more ? null : 'more'
			}
		});
	});
	await page.route('**/api/users/' + person.id, (r) => r.fulfill({ json: person }));
	await page.route('**/api/users/*/role', (r) => {
		person.role = (r.request().postDataJSON() as { role: string }).role;
		return r.fulfill({ status: 204 });
	});
	await page.route('**/api/users/*/permissions/*', (r) => {
		person.permissions = r.request().method() === 'PUT' ? ['feedback:read'] : [];
		return r.fulfill({ status: 204 });
	});
	await page.route('**/api/users/*/ticket', (r) => {
		expect(r.request().method()).toBe('DELETE');
		person.ticketBarcode = '';
		return r.fulfill({ status: 204 });
	});
	await page.goto('/tools/users');
	await page.getByRole('searchbox', { name: 'Поиск пользователей' }).fill('по');
	await page.getByRole('combobox', { name: 'Билет' }).selectOption({ label: 'С билетом' });
	await expect(page).toHaveURL(/q=.*ticket=yes/);
	await page.getByRole('button', { name: 'Показать ещё' }).click();
	const card = page.getByRole('link', { name: /Полина/ });
	await expect(card).toBeVisible();
	await inspect(page, 'users');
	await card.click();
	await expect(page.getByRole('heading', { name: 'Полина' })).toBeVisible();
	await page.getByRole('combobox', { name: 'Роль' }).selectOption('volunteer');
	await page.getByRole('button', { name: 'Сохранить роль' }).click();
	await expect(page.getByRole('button', { name: 'Сохранить роль' })).toHaveCount(0);
	expect(person.role).toBe('volunteer');
	const access = page.getByRole('switch', { name: 'Чтение обратной связи' });
	await access.click();
	await expect(access).toBeChecked();
	await access.click();
	await expect(access).not.toBeChecked();
	await inspect(page, 'user');
	await page.getByRole('button', { name: 'Отвязать билет' }).click();
	await page.getByRole('alertdialog').getByRole('button', { name: 'Отвязать' }).click();
	await expect(page.getByText(profile.ticketBarcode)).toHaveCount(0);
	expect(person.role).toBe('volunteer');
});

test('shows refunds, issues a batch and saves event roles', async ({ page }) => {
	await staffApi(page, ['tickets:manage']);
	const ticket = {
		id: '1',
		barcode: profile.ticketBarcode,
		role: 'visitor',
		createdAt: profile.createdAt,
		revokedAt: profile.createdAt,
		fromTicketscloud: true,
		usedBy: profile
	};
	await page.route('**/api/tickets?*', (r) =>
		r.fulfill({ json: { tickets: [ticket], total: 1, nextCursor: null } })
	);
	let roles: unknown[] = [];
	await page.route('**/api/tickets/tcloud-event-roles', (r) => {
		if (r.request().method() === 'GET')
			return r.fulfill({ json: { available: true, eventRoles: roles } });
		roles = (r.request().postDataJSON() as { eventRoles: unknown[] }).eventRoles;
		return r.fulfill({ status: 204 });
	});
	let batch: unknown;
	await page.route('**/api/ticket-batches', (r) => {
		batch = r.request().postDataJSON();
		return r.fulfill({ json: { barcodes: ['1111111111111111', '2222222222222222'] } });
	});
	await page.goto('/tools/tickets');
	await expect(page.getByText('Возврат')).toBeVisible();
	await expect(page.getByRole('link', { name: /Полина/ })).toHaveCount(0);
	await inspect(page, 'tickets');
	await page.getByRole('tab', { name: 'Выпуск' }).click();
	await page.getByRole('spinbutton', { name: 'Количество' }).fill('2');
	await page.getByRole('button', { name: 'Сгенерировать' }).click();
	await expect(page.getByText(/1111111111111111/)).toBeVisible();
	expect(batch).toMatchObject({ amount: 2, role: 'visitor', batchId: expect.any(String) });
	await page.getByRole('tab', { name: 'TicketsCloud' }).click();
	await page.getByRole('button', { name: 'Добавить мероприятие' }).click();
	await page.getByRole('textbox', { name: 'ID мероприятия 1' }).fill('fest');
	await page.getByRole('button', { name: 'Сохранить' }).click();
	await expect.poll(() => roles).toEqual([{ eventId: 'fest', role: 'visitor' }]);
});

test('sync access alone never exposes ticket management or the directory', async ({ page }) => {
	await staffApi(page, ['sync:run']);
	await page.route('**/api/sync/sources', (r) => r.fulfill({ json: { sources: [] } }));
	const requests: string[] = [];
	page.on('request', (req) => {
		if (/\/api\/(users|tickets)/.test(req.url())) requests.push(req.url());
	});
	await page.goto('/tools/tickets');
	await expect(page.getByRole('tab', { name: 'TicketsCloud' })).toBeVisible();
	await expect(page.getByRole('tab', { name: 'Выпуск' })).toHaveCount(0);
	await page.goto('/tools/users/' + profile.id);
	await expect(page.getByRole('alert')).toHaveText('У тебя нет доступа к списку пользователей');
	expect(requests).toEqual([]);
});
