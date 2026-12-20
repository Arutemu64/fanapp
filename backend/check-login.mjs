import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { createRequire } from 'node:module';

const require = createRequire(new URL('../frontend/package.json', import.meta.url));
const { chromium } = require('@playwright/test');
const [, , site, log, executablePath] = process.argv;
const url = new URL(site);
assert.ok(['localhost', '127.0.0.1'].includes(url.hostname));
const browser = await chromium.launch({ executablePath });
const email = `synthetic${Date.now()}@example.org`;
const password = crypto.randomUUID();
const headers = { 'X-FanFan-Client': 'web' };

async function openLogin() {
	const page = await browser.newPage({ baseURL: site, serviceWorkers: 'block' });
	await page.goto('/login?next=%2Fprofile%2Faccount');
	await page.getByRole('button', { name: 'Войти по почте' }).click();
	await page.getByLabel('Почта').fill(email);
	return page;
}

try {
	const page = await openLogin();
	await page.getByLabel('Почта').press('Enter');
	const code = page.getByLabel('Код подтверждения');
	await code.waitFor();
	const codes = (await readFile(log, 'utf8')).matchAll(/Development login code (\d{6})/g);
	await code.pressSequentially([...codes].at(-1)[1]);
	await page.waitForURL('**/profile/account');
	const profile = await (await page.request.get('/api/me')).json();
	assert.equal(profile.email, email);
	const result = await page.request.post('/api/me/password', {
		headers,
		data: { oldPassword: null, newPassword: password }
	});
	assert.equal(result.status(), 204);
	await page.context().close();

	const second = await openLogin();
	await second.getByRole('button', { name: 'Войти с паролем' }).click();
	const field = second.getByLabel('Пароль', { exact: true });
	await field.fill(password);
	await field.press('Enter');
	await second.waitForURL('**/profile/account');
	const again = await (await second.request.get('/api/me')).json();
	assert.equal(again.id, profile.id);
	assert.equal((await second.request.post('/api/auth/logout', { headers })).status(), 204);
	assert.equal((await second.request.get('/api/me')).status(), 401);
} finally {
	await browser.close();
}
