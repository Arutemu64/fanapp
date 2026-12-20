import assert from 'node:assert/strict';
import { createRequire } from 'node:module';
import { fileURLToPath } from 'node:url';

const require = createRequire(new URL('../frontend/package.json', import.meta.url));
const { chromium, expect } = require('@playwright/test');
const [, , site, executablePath] = process.argv;
assert.ok(['localhost', '127.0.0.1'].includes(new URL(site).hostname));
const template = fileURLToPath(new URL('../frontend/static/schedule-template.xlsx', import.meta.url));
const browser = await chromium.launch({ executablePath });
const options = { baseURL: site, serviceWorkers: 'block' };

try {
	const staff = await browser.newPage(options);
	const visitor = await browser.newPage(options);
	const login = await staff.request.post('/api/auth/login', {
		headers: { 'X-FanFan-Client': 'web' },
		data: { email: 'stageadmin@example.org', password: (await new Response(process.stdin).text()).trim() }
	});
	assert.equal(login.status(), 204);
	const initial = await visitor.request.get('/api/schedule');
	assert.deepEqual((await initial.json()).entries, [], 'Use a disposable empty programme');

	await visitor.goto('/schedule');
	await visitor.getByText('Программа пока пуста').waitFor();
	await staff.goto('/tools/schedule');
	await staff.getByLabel('Excel-файл').setInputFiles(template);
	await staff.getByRole('button', { name: 'Импортировать', exact: true }).click();
	await staff.getByText('Файл загружен. Программа обновлена.').waitFor();
	await visitor.getByRole('heading', { name: 'Открытие фестиваля' }).waitFor();

	await staff.goto('/schedule');
	const actions = staff.getByRole('button', { name: 'Управление выступлением' });
	await actions.nth(1).click();
	await staff.getByRole('button', { name: 'Пропустить', exact: true }).click();
	await staff.getByRole('button', { name: 'Пропустить', exact: true }).click();
	await visitor.getByText('Пропущено', { exact: true }).first().waitFor();

	await staff.goto('/schedule/changes');
	await staff.getByRole('button', { name: 'Отменить', exact: true }).click();
	await visitor.getByText('Пропущено', { exact: true }).first().waitFor({ state: 'hidden' });
	await staff.goto('/schedule');
	await actions.first().click();
	await staff.getByRole('button', { name: 'Отметить текущим' }).click();
	await staff.getByRole('button', { name: 'Отметить', exact: true }).click();
	await visitor.getByText('Сейчас', { exact: true }).first().waitFor();
	const schedule = await (await visitor.request.get('/api/schedule')).json();
	assert.equal(schedule.currentEventId, schedule.entries[0].id);
	assert.equal(schedule.entries[2].isSkipped, false);
	await expect(visitor.getByRole('button', { name: 'Управление выступлением' })).toHaveCount(0);
} finally {
	await browser.close();
}
