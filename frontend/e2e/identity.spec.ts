import { guestApi } from './api';
import { expect, test } from './browser';
import { config, visitor } from './data';
import { inspect } from './inspect';
const CAPTCHA_CHALLENGE = {
	parameters: {
		algorithm: 'PBKDF2/SHA-256',
		cost: 5000,
		keyLength: 32,
		keyPrefix: '687afc72cc05a84c0d4dd5ded62b86ed', // gitleaks:allow
		nonce: '1d8fa1307004e5bf19a024e955438c3e',
		salt: 'eb91ea0efa8c99bcbf08a8cd17d95e62',
		keySignature: 'cf27fc8a37aca2adec2a919739effb46e4873301fd81de1b3b0f6ab0612487f6'
	},
	signature: 'f43d43a355226d46303581c2f1b09278be5b5e1482d291efd5c799387c6f058e'
};

test.beforeEach(async ({ page }) => {
	await guestApi(page);
	await page.route('**/api/config', (route) =>
		route.fulfill({
			json: { ...config, deployment: { ...config.deployment, socialProviders: ['vk'] } }
		})
	);
	await page.route('**/api/auth/captcha-challenge', (route) =>
		route.fulfill({ json: { challenge: null } })
	);
});

test('a protected deep link survives ALTCHA, an incorrect code and a retry', async ({ page }) => {
	await page.route('**/api/auth/captcha-challenge', (route) =>
		route.fulfill({ json: { challenge: CAPTCHA_CHALLENGE } })
	);
	await page.route('**/api/auth/request-login-code', (route) => {
		const body = route.request().postDataJSON() as { email: string; captchaToken: string };
		expect(body.email).toBe(visitor.email);
		const token = JSON.parse(atob(body.captchaToken)) as { solution: { counter: number } };
		expect(token.solution.counter).toBe(750);
		return route.fulfill({ status: 204 });
	});
	await page.route('**/api/auth/login-with-code', async (route) => {
		const body = route.request().postDataJSON() as { code: string };
		if (body.code !== '654321')
			return route.fulfill({ status: 400, json: { code: 'INVALID_OTP_CODE' } });
		await page.route('**/api/me', (r) => r.fulfill({ json: visitor }));
		await route.fulfill({ status: 204 });
	});
	await page.goto('/profile/account?from=test');
	await expect(page.getByRole('link', { name: 'Войти через VK ID' })).toHaveAttribute(
		'href',
		'/api/auth/oauth/vk/start?next=%2Fprofile%2Faccount%3Ffrom%3Dtest'
	);
	await inspect(page, 'login');
	await page.getByRole('button', { name: 'Войти по почте' }).click();
	await page.getByRole('textbox', { name: 'Почта' }).fill('Anya@example.com');
	await page.getByRole('button', { name: 'Продолжить' }).click();
	const field = page.getByRole('textbox', { name: 'Код подтверждения' });
	await expect(field).toBeFocused({ timeout: 20000 });
	await field.fill('123456');
	await expect(page.getByRole('alert')).toContainText('Неверный');
	await expect(field).toHaveValue('');
	await field.fill('654321');
	await expect(page).toHaveURL('/profile/account?from=test');
	await expect(page.getByText(visitor.email ?? '')).toBeVisible();
	await inspect(page, 'account');
});

test('logout and password login on the same phone replace the whole account', async ({ page }) => {
	let current: typeof visitor | null = visitor;
	await page.route('**/api/me', (r) =>
		current ? r.fulfill({ json: current }) : r.fulfill({ status: 401 })
	);
	await page.route('**/api/auth/logout', (route) => {
		current = null;
		return route.fulfill({ status: 204 });
	});
	await page.route('**/api/auth/login', (route) => {
		expect(route.request().headers()['x-fanfan-client']).toBe('web');
		expect(route.request().postDataJSON()).toEqual({
			email: 'boris@example.com',
			password: 'Sample login passphrase'
		});
		current = {
			...visitor,
			id: '22222222-2222-4222-8222-222222222222',
			username: 'Boris',
			email: 'boris@example.com'
		};
		return route.fulfill({ status: 204 });
	});
	await page.goto('/profile');
	await expect(page.getByRole('link', { name: /Anya/ })).toBeVisible();
	await inspect(page, 'profile');
	await page.getByRole('button', { name: 'Выйти' }).click();
	await page.getByRole('dialog').getByRole('button', { name: 'Выйти' }).click();
	await expect(page).toHaveURL('/');
	await page.getByRole('link', { name: 'Профиль' }).click();
	await page.getByRole('link', { name: /Войти/ }).click();
	await page.getByRole('button', { name: 'Войти по почте' }).click();
	await page.getByRole('textbox', { name: 'Почта' }).fill('boris@example.com');
	await page.getByRole('button', { name: 'Войти с паролем' }).click();
	await page.goBack();
	await expect(page.getByRole('textbox', { name: 'Почта' })).toHaveValue('boris@example.com');
	await page.getByRole('button', { name: 'Войти с паролем' }).click();
	const password = page.getByLabel('Пароль', { exact: true });
	await password.fill('Sample login passphrase');
	await password.press('Enter');
	await page.getByRole('link', { name: /Boris/ }).click();
	await expect(page.getByText('boris@example.com')).toBeVisible();
	await expect(page.getByText(/anya/i)).toHaveCount(0);
});

test('an expired session clears protected screens and rejects external returns', async ({
	page
}) => {
	await page.route('**/api/me/email', (r) => r.fulfill({ status: 401 }));
	await page.route('**/api/me', (r) => r.fulfill({ json: visitor }), { times: 1 });
	await page.goto('/profile/account');
	await page.getByRole('button', { name: 'Изменить', exact: true }).click();
	await page.getByRole('textbox', { name: /Нов/ }).fill('new@example.com');
	await page.getByRole('button', { name: 'Отправить код' }).click();
	await expect(page).toHaveURL(/login\?next=/);
	await expect(page.getByText(visitor.email ?? '')).toHaveCount(0);
	await page.goto('/login?next=//example.com');
	await expect(page.getByRole('link', { name: 'Войти через VK ID' })).toHaveAttribute(
		'href',
		'/api/auth/oauth/vk/start'
	);
});

test('social sign-in returns with a fresh cookie and account edits refresh the profile', async ({
	page
}) => {
	let account = visitor;
	await page.route('**/api/auth/oauth/vk/start*', async (r) => {
		await page.route('**/api/me', async (route) => {
			if (route.request().method() === 'GET') return route.fulfill({ json: account });
			account = { ...account, ...(route.request().postDataJSON() as Partial<typeof visitor>) };
			return route.fulfill({ status: 204 });
		});
		await r.fulfill({
			contentType: 'text/html',
			body: '<script>location.replace("/profile/account")</script>'
		});
	});
	await page.goto('/login?next=/profile/account');
	await page.getByRole('link', { name: 'Войти через VK ID' }).click();
	await page.getByRole('button', { name: 'Редактировать' }).click();
	await page.getByRole('button', { name: 'Другой аватар' }).click();
	await page.getByRole('textbox', { name: 'Имя пользователя' }).fill('Nika');
	await page.getByRole('button', { name: 'Сохранить' }).click();
	await expect(page.getByText('@Nika')).toBeVisible();
	expect(account.avatarSeed).not.toEqual(visitor.avatarSeed);
	await page.getByRole('button', { name: 'Сменить пароль' }).click();
	await page.getByLabel('Новый пароль', { exact: true }).fill('not saved');
	await page.getByRole('button', { name: 'Отмена' }).click();
	await page.getByRole('button', { name: 'Сменить пароль' }).click();
	await expect(page.getByLabel('Новый пароль', { exact: true })).toHaveValue('');
});

test('Profile diagnostics can reset Vue caches without clearing unrelated storage', async ({
	page
}) => {
	await page.route('**/api/me', (r) => r.fulfill({ json: visitor }));
	await page.goto('/profile');
	await expect(page.getByRole('link', { name: /Anya/ })).toBeVisible();
	await page.evaluate(async () => {
		await caches.open('fanfan-vue-images');
		await caches.open('other-app');
	});
	const footer = page.getByRole('button', { name: /Версия|Без номера/ });
	await footer.click({ clickCount: 5 });
	const dialog = page.getByRole('dialog', { name: 'Диагностика' });
	await expect(dialog.getByRole('button', { name: 'Скопировать отчёт' })).toBeEnabled();
	await dialog.getByRole('button', { name: 'Сбросить кэш и перезагрузить' }).click();
	await Promise.all([
		page.waitForEvent('load'),
		dialog.getByRole('button', { name: 'Сбросить', exact: true }).click()
	]);
	await expect(page.getByRole('link', { name: /Anya/ })).toBeVisible();
	expect(await page.evaluate(() => caches.keys())).toEqual(['other-app']);
});
