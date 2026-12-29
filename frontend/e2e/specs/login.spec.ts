import type { Page, Route } from '@playwright/test';

import type { CaptchaChallengeResponse } from '../../src/lib/api/generated/types.gen';

import { expect, json, loggedInAs, problem, test } from '../fixtures';
import { deployment, publicConfig } from '../mocks/defaults';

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

async function openEmailStep(page: Page, url = '/login') {
	await page.goto(url);
	await page.getByRole('button', { name: 'Войти по почте' }).click();
	return page.getByLabel('Почта');
}

test('waits for provider discovery before showing email as the only option', async ({ page }) => {
	const pending = Promise.withResolvers<Route>();
	await page.route('**/api/config', pending.resolve, { times: 1 });
	await page.goto('/login', { waitUntil: 'commit' });
	const request = await pending.promise;
	const email = page.getByRole('button', { name: 'Войти по почте' });
	const social = page.getByRole('link', { name: /^Войти через / });
	try {
		await expect(page.getByRole('heading', { name: 'Вход' })).toBeVisible();
		await expect(social).toHaveCount(0);
		await expect(email).toHaveCount(0);
	} finally {
		await request.fulfill({ json: publicConfig });
	}
	await expect(email).toBeVisible();
	await expect(social).toHaveCount(0);
	await expect(page.getByRole('button', { name: 'Повторить' })).toHaveCount(0);
});

test('a late config response does not interrupt email login', async ({ page }) => {
	const pending = Promise.withResolvers<Route>();
	await page.route('**/api/config', pending.resolve, { times: 1 });
	await page.goto('/login', { waitUntil: 'commit' });
	const request = await pending.promise;
	try {
		const email = page.getByRole('button', { name: 'Войти по почте' });
		await expect(email).toBeVisible({ timeout: 10_000 });
		await email.click();
		await page.getByLabel('Почта').fill('ann@example.com');
	} finally {
		await request.fulfill({
			json: { ...publicConfig, deployment: { ...deployment, socialProviders: ['vk'] } }
		});
	}
	await expect(page.getByLabel('Почта')).toHaveValue('ann@example.com');
	await page.getByRole('button', { name: 'Назад' }).click();
	await expect(page.getByRole('link', { name: 'Войти через VK ID' })).toBeVisible();
});

test('keeps email login available when provider discovery fails', async ({ page, api }) => {
	api.use({ 'GET /config': { status: 500 } });
	await page.goto('/login');
	await expect(page.getByRole('button', { name: 'Войти по почте' })).toBeVisible();
	await expect(page.getByRole('link', { name: /^Войти через / })).toHaveCount(0);
	await expect(page.getByText('Не удалось загрузить другие способы входа.')).toBeVisible();
	api.use({
		'GET /config': json({ ...publicConfig, deployment: { ...deployment, socialProviders: ['vk'] } })
	});
	await page.getByRole('button', { name: 'Повторить' }).click();
	await expect(page.getByRole('link', { name: 'Войти через VK ID' })).toBeVisible();
	await expect(page.getByRole('button', { name: 'Повторить' })).toHaveCount(0);
});

test.describe('email login', { tag: ['@critical', '@webkit'] }, () => {
	test('returns to the protected destination after a successful email code', async ({
		page,
		api
	}) => {
		const address = 'ann@example.com';
		const otp = '123456';
		api.use({
			'POST /auth/request-login-code': { status: 204 },
			'POST /auth/login-with-code': (route) => {
				expect(route.request().headers()['x-fanfan-client']).toBe('web');
				const submitted: unknown = route.request().postDataJSON();
				expect(submitted).toEqual({ email: address, code: otp });
				api.use(loggedInAs({ email: address }));
				return { status: 204 };
			}
		});

		await page.goto('/notifications');
		await expect(page).toHaveURL('/login?next=%2Fnotifications');
		await page.getByRole('button', { name: 'Войти по почте' }).click();
		const email = page.getByLabel('Почта');
		await email.fill(address);
		await email.press('Enter');

		const code = page.getByLabel('Код подтверждения');
		await expect(code).toBeFocused();
		await code.pressSequentially(otp);

		await expect(page).toHaveURL('/notifications');
		await expect(page.getByRole('heading', { name: 'Уведомления' })).toBeVisible();
	});

	test('fits the email address and all code digits at a larger browser font size', async ({
		page,
		context,
		api,
		browserName
	}) => {
		// eslint-disable-next-line playwright/no-skipped-test -- CDP is available only in Chromium
		test.skip(browserName !== 'chromium', 'Changing the browser default font size requires CDP');
		api.use({ 'POST /auth/request-login-code': { status: 204 } });
		await page.setViewportSize({ width: 320, height: 700 });
		const cdp = await context.newCDPSession(page);
		await cdp.send('Page.setFontSizes', { fontSizes: { standard: 32 } });

		const email = await openEmailStep(page);
		await email.fill('ann@example.com');
		await email.press('Enter');
		await expect(page.getByLabel('Код подтверждения')).toBeFocused();
		await expect(page.locator('html')).toHaveCSS('font-size', '32px');

		const notice = page.getByRole('status').filter({ hasText: 'Код отправлен' });
		await expect(notice).toContainText('ann@example.com');
		const textFits = await notice.evaluate(async (element) => {
			await document.fonts.ready;
			const bounds = element.getBoundingClientRect();
			const range = document.createRange();
			range.selectNodeContents(element);
			const { left, right } = range.getBoundingClientRect();
			return left >= bounds.left && right <= bounds.right;
		});
		expect(textFits).toBe(true);

		await expect(page.locator('[data-slot="input-otp-slot"]')).toHaveCount(6);
		const cellsFit = await page.locator('[data-slot="input-otp-slot"]').evaluateAll((cells) =>
			cells.every((cell) => {
				const { left, right } = cell.getBoundingClientRect();
				return left >= 0 && right <= document.documentElement.clientWidth;
			})
		);
		expect(cellsFit).toBe(true);
	});

	test('validates on submit, not while typing', async ({ page }) => {
		const email = await openEmailStep(page);
		await expect(email).toBeFocused();

		await email.pressSequentially('ann');
		await expect(page.getByRole('alert')).toHaveCount(0);

		await email.press('Enter');
		await expect(page.getByRole('alert')).toHaveText('Введи адрес в формате name@example.com');
		await expect(email).toHaveAttribute('aria-invalid', 'true');
	});

	test('the back gesture steps back through the flow, keeping the address', async ({
		page,
		api
	}) => {
		api.use({ 'POST /auth/request-login-code': { status: 204 } });
		const loginUrl = '/login?next=%2Fmap%3Ffloor%3D2';
		const email = await openEmailStep(page, loginUrl);
		await expect(page).toHaveURL(loginUrl);
		await email.fill('ann@example.com');
		await email.press('Enter');

		const code = page.getByLabel('Код подтверждения');
		await expect(code).toBeFocused();
		await expect(page).toHaveURL(loginUrl);
		await expect(page.getByRole('status')).toContainText('ann@example.com');

		await page.goBack();
		await expect(email).toHaveValue('ann@example.com');
		await expect(email).toBeFocused();

		await page.goBack();
		await expect(page).toHaveURL(loginUrl);
		await expect(page.getByRole('button', { name: 'Войти по почте' })).toBeVisible();
	});

	test('solves the captcha in the background and sends its proof with the request', async ({
		page,
		api
	}) => {
		let sentToken: unknown;
		api.use({
			'GET /auth/captcha-challenge': json<CaptchaChallengeResponse>({
				challenge: CAPTCHA_CHALLENGE
			}),
			'POST /auth/request-login-code': (route) => {
				sentToken = (route.request().postDataJSON() as { captchaToken: unknown }).captchaToken;
				return { status: 204 };
			}
		});
		const email = await openEmailStep(page);
		await email.fill('ann@example.com');
		await email.press('Enter');
		await expect(page.getByLabel('Код подтверждения')).toBeFocused();

		expect(typeof sentToken).toBe('string');
		const payload = JSON.parse(atob(sentToken as string)) as {
			challenge: unknown;
			solution: { counter: number; derivedKey: string };
		};
		expect(payload.challenge).toEqual(CAPTCHA_CHALLENGE);
		expect(payload.solution.counter).toBe(750);
		expect(payload.solution.derivedKey.startsWith(CAPTCHA_CHALLENGE.parameters.keyPrefix)).toBe(
			true
		);
	});

	test('a rate-limited captcha says when to retry', async ({ page, api }) => {
		api.use({
			'GET /auth/captcha-challenge': problem('TOO_MANY_LOGIN_CODE_REQUESTS', 429, {
				retryAfter: 42
			})
		});
		const email = await openEmailStep(page);
		await email.fill('ann@example.com');
		await email.press('Enter');

		await expect(page.getByRole('alert')).toHaveText('Попробуй ещё раз через 42 сек.');
	});

	test('the on-screen back returns focus to the control that opened the step', async ({ page }) => {
		await openEmailStep(page);
		await page.getByRole('button', { name: 'Назад' }).click();

		await expect(page.getByRole('button', { name: 'Войти по почте' })).toBeFocused();
	});

	test('a code that lands after leaving the step does not reopen the flow', async ({
		page,
		api
	}) => {
		let deliver = () => {};
		const delivered = new Promise<void>((resolve) => (deliver = resolve));
		let requested = () => {};
		const requestSeen = new Promise<void>((resolve) => (requested = resolve));
		api.use({
			'POST /auth/request-login-code': async () => {
				requested();
				await delivered;
				return { status: 204 };
			}
		});
		const email = await openEmailStep(page);
		await email.fill('ann@example.com');
		await email.press('Enter');
		await requestSeen;

		await page.getByRole('button', { name: 'Назад' }).click();
		await expect(page.getByRole('button', { name: 'Войти по почте' })).toBeVisible();
		const lateResponse = page.waitForResponse('**/auth/request-login-code');
		deliver();
		await lateResponse;
		await expect(page.getByLabel('Код подтверждения')).toHaveCount(0);
		await expect(page.getByRole('button', { name: 'Войти по почте' })).toBeVisible();
	});

	test('offers the guest exit on the options screen only', async ({ page }) => {
		await page.goto('/login');
		const leave = page.getByRole('button', { name: 'Продолжить без входа' });
		await expect(leave).toBeVisible();

		await page.getByRole('button', { name: 'Войти по почте' }).click();
		await expect(page.getByLabel('Почта')).toBeFocused();
		await expect(leave).toHaveCount(0);
	});

	test('a rejected code is cleared and announced, with focus kept in the field', async ({
		page,
		api
	}) => {
		api.use({
			'POST /auth/request-login-code': { status: 204 },
			'POST /auth/login-with-code': problem('INVALID_OTP_CODE', 400)
		});
		const email = await openEmailStep(page);
		await email.fill('ann@example.com');
		await email.press('Enter');

		const code = page.getByLabel('Код подтверждения');
		await expect(code).toBeFocused();

		const cells = page.locator('[data-slot="input-otp-slot"]');
		await expect(cells.first()).toHaveAttribute('data-active', 'true');
		await expect(cells.nth(1)).toHaveAttribute('data-active', 'false');
		await code.pressSequentially('a1');
		await expect(cells.nth(1)).toHaveAttribute('data-active', 'true');
		await code.pressSequentially('2b3456');

		await expect(page.getByRole('alert')).toHaveText('Неверный или устаревший код');
		await expect(code).toHaveValue('');
		await expect(code).toBeFocused();
	});
});

test('password login sends JSON with the browser write header', async ({ page, api }) => {
	const address = 'ann@example.com';
	const password = 'Sample login passphrase';
	api.use({
		'POST /auth/login': (route) => {
			const request = route.request();
			expect(request.headers()['x-fanfan-client']).toBe('web');
			expect(request.headers()['content-type']).toContain('application/json');
			expect(request.postDataJSON()).toEqual({ email: address, password });
			api.use(loggedInAs({ email: address, hasPassword: true }));
			return { status: 204 };
		}
	});
	const email = await openEmailStep(page, '/login?next=%2Fprofile');
	await email.fill(address);
	await page.getByRole('button', { name: 'Войти с паролем' }).click();
	const field = page.getByLabel('Пароль', { exact: true });
	await field.fill(password);
	await field.press('Enter');
	await expect(page).toHaveURL('/profile');
});

test('password login offers the code as the way out', { tag: '@webkit' }, async ({ page }) => {
	const email = await openEmailStep(page);
	await email.fill('ann@example.com');
	await page.getByRole('button', { name: 'Войти с паролем' }).click();

	await expect(page.getByLabel('Пароль', { exact: true })).toBeFocused();

	await page.getByRole('button', { name: 'Войти по коду без пароля' }).click();
	await expect(email).toHaveValue('ann@example.com');
});

test(
	'the options, email and code steps have no WCAG A/AA violations',
	{ tag: '@a11y' },
	async ({ page, api, expectAccessible }) => {
		api.use({
			'GET /config': json({
				...publicConfig,
				deployment: { ...deployment, socialProviders: ['vk', 'telegram'] }
			}),
			'POST /auth/request-login-code': { status: 204 }
		});
		await page.goto('/login');
		await expect(page.getByRole('link', { name: 'Войти через VK ID' })).toBeVisible();
		await expectAccessible();

		await page.getByRole('button', { name: 'Войти по почте' }).click();
		const email = page.getByLabel('Почта');
		await email.press('Enter');
		await expect(page.getByRole('alert')).toBeVisible();
		await expectAccessible();

		await email.fill('ann@example.com');
		await email.press('Enter');
		await expect(page.getByLabel('Код подтверждения')).toBeFocused();
		await expect(page.getByText('Код отправлен на ann@example.com.')).toBeVisible();
		await expectAccessible();
	}
);
