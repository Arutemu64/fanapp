import { fileURLToPath } from 'node:url';

import { expect, test } from './browser';
import { config } from './data';
import { inspect } from './inspect';
import { staffApi } from './staff';

test('imports the Excel template and validates timings', async ({ page }) => {
	await staffApi(page, ['schedule:setup']);
	let timings: unknown;
	let upload = '';
	await page.route('**/api/schedule/settings', (r) => {
		if (r.request().method() === 'GET')
			return r.fulfill({ json: { announcementCooldownSeconds: 60, changeoverSeconds: 30 } });
		timings = r.request().postDataJSON();
		return r.fulfill({ status: 204 });
	});
	await page.route('**/api/schedule/import', (r) => {
		upload = r.request().postDataBuffer()?.toString('latin1') ?? '';
		return r.fulfill({ status: 204 });
	});
	await page.goto('/tools/schedule');
	await page
		.getByLabel('Excel-файл')
		.setInputFiles(fileURLToPath(new URL('../public/schedule-template.xlsx', import.meta.url)));
	await expect(page.getByText('schedule-template.xlsx', { exact: false })).toBeVisible();
	await inspect(page, 'import');
	await page.getByRole('button', { name: 'Импортировать' }).click();
	await expect(page.getByText('Файл загружен. Программа обновлена.')).toBeVisible();
	await expect(page.getByLabel('Excel-файл')).toHaveValue('');
	await expect(page.getByText('schedule-template.xlsx', { exact: false })).toHaveCount(0);
	expect(upload).toContain('filename="schedule-template.xlsx"');
	await page.getByRole('tab', { name: 'Тайминги' }).click();
	const change = page.getByRole('spinbutton', { name: /Пауза между выступлениями/ });
	const save = page.getByRole('button', { name: 'Сохранить' });
	await change.fill('601');
	await save.click();
	await expect(page.getByRole('alert')).toHaveText('Введи целое число от 0 до 600');
	await change.fill('40');
	await save.click();
	await expect(save).toBeDisabled();
	await expect
		.poll(() => timings)
		.toEqual({ announcementCooldownSeconds: 60, changeoverSeconds: 40 });
});

test('corrects the venue date range and saves both sections in one update', async ({ page }) => {
	await staffApi(page);
	const writes: unknown[] = [];
	await page.route('**/api/settings', (r) => {
		if (r.request().method() === 'GET')
			return r.fulfill({
				json: {
					festivalStartsAt: config.festivalStartsAt,
					festivalEndsAt: config.festivalEndsAt,
					questEnabled: true,
					questMaxAward: 100,
					questCancelWindowMinutes: 10,
					festEngineEnabled: true
				}
			});
		writes.push(r.request().postDataJSON());
		return r.fulfill({ status: 204 });
	});
	await page.goto('/tools/settings');
	const start = page.getByLabel('Начало фестиваля');
	const end = page.getByLabel('Конец фестиваля');
	await expect(start).toHaveValue('2027-04-01T09:00');
	await end.fill('2027-04-01T09:00');
	await end.blur();
	const error = page.getByText('Конец фестиваля должен быть позже начала');
	await expect(error).toBeVisible();
	await start.fill('2027-03-31T12:00');
	await expect(error).toBeHidden();
	await page.getByRole('switch', { name: 'Обновлять программу из FestEngine' }).click();
	await page.getByRole('spinbutton', { name: 'Максимум баллов за одно начисление' }).fill('50');
	await inspect(page, 'settings');
	const save = page.getByRole('button', { name: 'Сохранить' });
	await save.click();
	await expect(page.getByText('Настройки фестиваля сохранены')).toBeVisible();
	await expect(save).toBeDisabled();
	expect(writes).toEqual([
		expect.objectContaining({
			festEngineEnabled: false,
			questMaxAward: 50,
			festivalStartsAt: expect.stringMatching(/^2027-03-31T07:00/)
		})
	]);
});

test('follows sync without a live event and refreshes the source on completion', async ({
	page
}) => {
	await staffApi(page, ['sync:run']);
	const run = {
		id: '123',
		source: 'cosplay2',
		trigger: 'manual',
		createdAt: '2026-12-01T12:00:00Z',
		startedAt: null,
		finishedAt: null,
		status: 'pending',
		error: null,
		result: null,
		newTickets: null,
		revokedTickets: null
	};
	const done = {
		...run,
		status: 'finished',
		finishedAt: '2026-12-01T12:05:00Z',
		result: 'Загружено 12 участников'
	};
	let started = false;
	let finished = false;
	let refreshed = false;
	await page.route('**/api/sync/sources', (r) => {
		const lastRun = finished ? done : started ? run : null;
		refreshed = finished;
		return r.fulfill({
			json: {
				sources: [
					{
						source: 'cosplay2',
						available: true,
						lastRun,
						recentRuns: lastRun ? [lastRun] : [],
						lastSuccessAt: null
					}
				]
			}
		});
	});
	await page.route('**/api/sync/cosplay2?*', (r) => {
		started = true;
		return r.fulfill({ status: 202, json: run });
	});
	let polls = 0;
	await page.route('**/api/sync/runs/123', (r) => {
		finished = ++polls > 1;
		return r.fulfill({
			json: finished ? done : { ...run, status: 'running', startedAt: run.createdAt }
		});
	});
	await page.goto('/tools/sync');
	await page.getByRole('button', { name: 'Синхронизировать' }).click();
	await expect(page.getByText('Выполняется')).toBeVisible();
	await expect(page.getByText(done.result)).toBeVisible({ timeout: 15000 });
	await expect.poll(() => refreshed).toBe(true);
	await inspect(page, 'sync');
});
