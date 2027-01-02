import type { MailingResponse } from '../src/lib/api/generated/index.js';

import { expect, test } from './browser';
import { config } from './data';
import { inspect } from './inspect';
import { staffApi } from './staff';

test('selects an audience, follows the mailing and confirms recall', async ({ page }) => {
	await staffApi(page, ['notifications:send']);
	const mailings: MailingResponse[] = [];
	await page.route(/\/api\/notifications\/broadcasts(\?.*)?$/, async (r) => {
		if (r.request().method() === 'POST') {
			const { mailingId, roles, body } = r.request().postDataJSON() as {
				mailingId: string;
				roles: MailingResponse['roles'];
				body: string;
			};
			mailings.push({
				id: mailingId,
				roles,
				body,
				status: 'pending',
				createdBy: null,
				createdAt: config.festivalStartsAt,
				totalCount: 2
			});
			return r.fulfill({ json: { mailingId } });
		}
		await r.fulfill({ json: { mailings, nextCursor: null } });
		const latest = mailings[0];
		if (latest?.status === 'pending') latest.status = 'finished';
	});
	await page.route('**/api/notifications/broadcasts/*/cancel', (r) => {
		const item = mailings[0];
		if (!item) throw new Error('Expected mailing');
		expect(r.request().url()).toContain(item.id);
		item.status = 'cancelled';
		return r.fulfill({ status: 204 });
	});
	await page.goto('/tools/broadcast');
	await page.getByRole('textbox', { name: 'Текст уведомления' }).fill('  Сбор у сцены  ');
	const send = page.getByRole('button', { name: 'Отправить рассылку' });
	await send.click();
	await expect(page.getByRole('alert')).toHaveText('Выбери хотя бы одну группу пользователей');
	await page.getByRole('checkbox', { name: 'Участники' }).check();
	await page.getByRole('checkbox', { name: 'Волонтёры' }).check();
	await inspect(page, 'broadcast');
	await send.click();
	await expect(page.getByText('В очереди', { exact: true })).toBeVisible();
	await expect(page.getByText('В ленте', { exact: true })).toBeVisible({ timeout: 10000 });
	expect(mailings).toEqual([
		expect.objectContaining({ roles: ['participant', 'volunteer'], body: 'Сбор у сцены' })
	]);
	await page.getByRole('button', { name: 'Отозвать', exact: true }).click();
	await page.getByRole('alertdialog').getByRole('button', { name: 'Отозвать рассылку' }).click();
	await expect(page.getByText('Отозвана', { exact: true })).toBeVisible();
});

test('pages staff feedback and hides it on connection loss', async ({ page, context }) => {
	await staffApi(page, ['feedback:read']);
	await page.route(/\/api\/feedback\?/, (r) => {
		const more = new URL(r.request().url()).searchParams.get('cursor') === 'more';
		return r.fulfill({
			json: {
				feedback: [
					{
						id: more ? '2' : '1',
						text: more ? 'Нужна вода' : 'Спасибо',
						user: { id: '3', username: 'Рита' },
						createdAt: config.festivalStartsAt
					}
				],
				nextCursor: more ? null : 'more'
			}
		});
	});
	await page.goto('/tools/feedback');
	await page.getByRole('button', { name: 'Показать ещё' }).click();
	await expect(page.getByText('Нужна вода')).toBeVisible();
	await expect(page.getByText('Спасибо')).toBeVisible();
	await inspect(page, 'staff-feedback');
	await context.setOffline(true);
	await expect(page.getByRole('heading', { name: 'Раздел доступен только онлайн' })).toBeVisible();
	await expect(page.getByText('Нужна вода')).toHaveCount(0);
	await context.setOffline(false);
	await expect(page.getByText('Спасибо')).toBeVisible();
});

test('sets and clears the voting period, toggles a nomination and draws a winner', async ({
	page
}) => {
	await staffApi(page, ['voting:manage']);
	const nomination = {
		id: '1',
		title: 'Караоке',
		code: 'K',
		leader: null,
		totalVotes: 0,
		isVotable: false
	};
	const periods: unknown[] = [];
	await page.route('**/api/voting/dashboard', (r) =>
		r.fulfill({
			json: {
				votingStartsAt: null,
				votingEndsAt: null,
				contestPoolSize: 4,
				nominations: [nomination]
			}
		})
	);
	await page.route('**/api/voting/nominations/1', (r) => {
		nomination.isVotable = (r.request().postDataJSON() as { isVotable: boolean }).isVotable;
		return r.fulfill({ status: 204 });
	});
	await page.route('**/api/voting/time-range', (r) => {
		periods.push(r.request().postDataJSON());
		return r.fulfill({ status: 204 });
	});
	await page.route('**/api/voting/contest/draw', (r) =>
		r.fulfill({ json: { winner: { id: '1', username: 'Алёна', role: 'visitor' }, poolSize: 4 } })
	);
	await page.goto('/tools/voting');
	await page.getByLabel('Начало', { exact: true }).fill('2027-04-01T10:00');
	await page.getByLabel('Конец', { exact: true }).fill('2027-04-01T16:00');
	await inspect(page, 'staff-voting');
	await page.getByRole('button', { name: 'Сохранить' }).click();
	await expect
		.poll(() => periods)
		.toEqual([
			{
				votingStartsAt: expect.stringMatching(/^2027-04-01T05:00/),
				votingEndsAt: expect.stringMatching(/^2027-04-01T11:00/)
			}
		]);
	await page.getByRole('button', { name: 'Сбросить' }).click();
	await expect.poll(() => periods[1]).toEqual({ votingStartsAt: null, votingEndsAt: null });
	const karaoke = page.getByRole('switch', { name: 'Караоке' });
	await karaoke.click();
	await expect(karaoke).toBeEnabled();
	await expect(karaoke).toBeChecked();
	expect(nomination.isVotable).toBe(true);
	await page.getByRole('button', { name: 'Разыграть', exact: true }).click();
	await expect(page.getByText('Алёна')).toBeVisible();
});

test('locks venue times without deployment data and restores a rejected switch', async ({
	page
}) => {
	await staffApi(page);
	await page.route('**/api/config', (r) => r.fulfill({ json: { ...config, deployment: null } }));
	await page.route('**/api/voting/dashboard', (r) =>
		r.fulfill({
			json: {
				votingStartsAt: null,
				votingEndsAt: null,
				contestPoolSize: 0,
				nominations: [
					{ id: '1', title: 'Дефиле', code: 'D', isVotable: true, totalVotes: 0, leader: null }
				]
			}
		})
	);
	await page.route('**/api/voting/nominations/1', (r) =>
		r.fulfill({ status: 404, json: { code: 'NOMINATION_NOT_FOUND' } })
	);
	await page.goto('/tools/voting');
	await expect(page.getByText(/Не удалось узнать часовой пояс/)).toBeVisible();
	await expect(page.getByLabel('Начало', { exact: true })).toHaveCount(0);
	const control = page.getByRole('switch', { name: 'Дефиле' });
	await control.click();
	await expect(page.getByText(/Номинация не найдена|Не удалось изменить номинацию/)).toBeVisible();
	await expect(control).toBeChecked();
});

test('keeps a broadcast draft private and unsent through a connection drop', async ({
	page,
	context
}) => {
	await staffApi(page, ['notifications:send']);
	let sent = 0;
	await page.route('**/api/notifications/broadcasts**', (r) => {
		if (r.request().method() === 'POST') sent++;
		return r.fulfill({ json: { mailings: [], nextCursor: null } });
	});
	await page.goto('/tools/broadcast');
	const field = page.getByRole('textbox', { name: 'Текст уведомления' });
	const volunteers = page.getByRole('checkbox', { name: 'Волонтёры' });
	await field.fill('Регистрация в холле');
	await volunteers.check();
	await context.setOffline(true);
	await expect(page.getByRole('heading', { name: 'Раздел доступен только онлайн' })).toBeVisible();
	await expect(page.getByRole('button', { name: 'Отправить рассылку' })).toHaveCount(0);
	await context.setOffline(false);
	await expect(field).toHaveValue('Регистрация в холле');
	await expect(volunteers).toBeChecked();
	expect(sent).toBe(0);
});
