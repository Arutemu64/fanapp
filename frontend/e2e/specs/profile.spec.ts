import { readFileSync } from 'node:fs';

import { expect, json, loggedInAs, organizer, problem, test } from '../fixtures';
import { deployment, publicConfig } from '../mocks/defaults';

const BLANK_PNG =
	'iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAIAAACQd1PeAAAADElEQVR4nGP4//8/AAX+Av4N70a4AAAAAElFTkSuQmCC';

test.describe('profile hub', () => {
	test(
		'keeps the theme and its controls in sync across tabs',
		{ tag: '@webkit' },
		async ({ page, context }) => {
			const otherTab = await context.newPage();
			await page.emulateMedia({ colorScheme: 'dark' });
			await otherTab.emulateMedia({ colorScheme: 'dark' });
			await page.goto('/profile');
			await otherTab.goto('/profile');

			const light = otherTab.getByRole('button', { name: 'Светлая' });
			await expect(otherTab.getByRole('button', { name: 'Авто' })).toHaveAttribute(
				'aria-pressed',
				'true'
			);
			await page.getByRole('button', { name: 'Светлая' }).click();
			await expect(light).toHaveAttribute('aria-pressed', 'true');
			await expect(otherTab.locator('html')).toHaveCSS('color-scheme', 'light');

			await page.getByRole('button', { name: 'Авто' }).click();
			await expect(light).toHaveAttribute('aria-pressed', 'false');
			await expect(otherTab.locator('html')).toHaveClass('dark');
		}
	);

	test('offers a guest the login entry point, returning to the hub', async ({ page }) => {
		await page.goto('/profile');

		const login = page.getByRole('main').getByRole('link', { name: 'Войти' });
		await expect(login).toBeVisible();
		await expect(login).toHaveAttribute('href', '/login?next=%2Fprofile');
		await expect(page.getByRole('button', { name: 'Выйти' })).toHaveCount(0);
	});

	test(
		'carries the return path through a social login start',
		{ tag: '@webkit' },
		async ({ page, api }) => {
			api.use({
				'GET /config': json({
					...publicConfig,
					deployment: { ...deployment, socialProviders: ['vk'] }
				})
			});
			await page.goto('/login?next=%2Fprofile');

			const vk = page.getByRole('link', { name: 'Войти через VK ID' });
			await expect(vk).toHaveAttribute('href', /\/auth\/oauth\/vk\/start\?next=%2Fprofile$/);
		}
	);

	test('shows a visitor their settings and logout, but no toolbox', async ({ page, api }) => {
		api.use(loggedInAs());
		await page.goto('/profile');

		const main = page.getByRole('main');
		await expect(main.getByRole('link', { name: /@ЛунныйЛис07/ })).toBeVisible();
		await expect(main.getByRole('link', { name: /Билет/ })).toContainText('Не привязан');
		await expect(main.getByRole('link', { name: /Уведомления/ })).toContainText('Выключены');
		await expect(main.getByRole('link', { name: 'Обратная связь' })).toBeVisible();
		await expect(main.getByRole('link', { name: 'Инструменты' })).toHaveCount(0);
		await expect(main.getByRole('button', { name: 'Выйти' })).toBeVisible();
	});

	test('counts linked VK as a notification channel on the hub', async ({ page, api }) => {
		api.use(loggedInAs({ socialIdentities: [{ provider: 'vk', canUnlink: false }] }));
		await page.goto('/profile');

		await expect(page.getByRole('main').getByRole('link', { name: /Уведомления/ })).toContainText(
			'Включены'
		);
	});

	test('turns VK on only once the community may write', async ({ page, api }) => {
		let allowed = false;
		api.use({
			...loggedInAs({
				socialIdentities: [{ provider: 'vk', canUnlink: false }],
				settings: {
					receiveAllAnnouncements: true,
					receiveTelegramNotifications: true,
					receiveVkNotifications: false
				}
			}),
			'POST /me/connections/vk/notifications': () =>
				allowed ? { status: 204, body: '' } : problem('VK_MESSAGES_NOT_ALLOWED', 409)
		});
		await page.goto('/profile/notifications');

		await page.getByRole('switch', { name: /ВКонтакте/ }).click();
		const dialog = page.getByRole('dialog', { name: 'Уведомления во ВКонтакте' });
		await dialog.getByRole('button', { name: 'Проверить' }).click();
		await expect(dialog.getByRole('alert')).toContainText('Сообщество пока не может тебе писать');

		allowed = true;
		await dialog.getByRole('button', { name: 'Проверить' }).click();
		await expect(dialog).toBeHidden();
		expect(api.countCalls('PATCH /me/settings')).toBe(0);
	});

	test('turns Telegram back on once the bot gets through', async ({ page, api }) => {
		let blocked = true;
		api.use({
			...loggedInAs({
				socialIdentities: [{ provider: 'telegram', canUnlink: false }],
				settings: {
					receiveAllAnnouncements: true,
					receiveTelegramNotifications: false,
					receiveVkNotifications: false
				}
			}),
			'POST /me/connections/telegram/notifications': () =>
				blocked ? problem('TELEGRAM_BOT_BLOCKED', 409) : { status: 204, body: '' }
		});
		await page.goto('/profile/notifications');

		await page.getByRole('switch', { name: /Telegram/ }).click();
		const dialog = page.getByRole('dialog', { name: 'Уведомления в Telegram' });
		await dialog.getByRole('button', { name: 'Проверить' }).click();
		await expect(dialog.getByRole('alert')).toContainText('Бот не может тебе писать');

		blocked = false;
		await dialog.getByRole('button', { name: 'Проверить' }).click();
		await expect(dialog).toBeHidden();
	});

	test(
		'opens the toolbox from the organizer profile and keeps its tab selected',
		{ tag: '@critical' },
		async ({ page, api }) => {
			api.use(organizer());
			await page.goto('/profile');

			const main = page.getByRole('main');
			await main.getByRole('link', { name: 'Инструменты' }).click();
			await expect(page).toHaveURL('/tools');
			await expect(main.getByText('Инструменты для работы на фестивале.')).toBeVisible();
			await expect(main.getByRole('link', { name: 'Пользователи' })).toBeVisible();
			await expect(main.getByRole('link', { name: 'Синхронизация' })).toBeVisible();

			const nav = page.getByRole('navigation', { name: 'Разделы' });
			await expect(nav.getByRole('link', { name: 'Профиль' })).toHaveAttribute(
				'aria-current',
				'location'
			);
		}
	);
});

test.describe('profile settings on a phone', { tag: '@webkit' }, () => {
	test('links a ticket from the keyboard and shows a miss under the field', async ({
		page,
		api
	}) => {
		let sentBarcode: unknown;
		api.use({
			...loggedInAs(),
			'POST /me/ticket': (route) => {
				sentBarcode = (route.request().postDataJSON() as { barcode: string }).barcode;
				return problem('TICKET_NOT_FOUND', 404);
			}
		});
		await page.goto('/profile/ticket');

		const field = page.getByLabel('Номер билета');
		await field.fill('fan-7k4q9m');
		await field.press('Enter');

		await expect(field).toHaveAttribute('aria-invalid', 'true');
		await expect(page.getByRole('alert')).toHaveText('Билет не найден');
		expect(sentBarcode).toBe('fan-7k4q9m');
	});

	test('links a ticket from a screenshot picked in the scanner', async ({ page, api }) => {
		let sentBarcode: unknown;
		api.use({
			...loggedInAs(),
			'POST /me/ticket': (route) => {
				sentBarcode = (route.request().postDataJSON() as { barcode: string }).barcode;
				return problem('TICKET_NOT_FOUND', 404);
			}
		});
		await page.goto('/profile/ticket');

		await page.getByRole('button', { name: 'Сканировать билет' }).click();
		const dialog = page.getByRole('dialog', { name: 'Сканирование билета' });
		await dialog.locator('input[type="file"]').setInputFiles({
			name: 'ticket.jpg',
			mimeType: 'image/jpeg',
			buffer: readFileSync(new URL('../media/ticket-qr.mjpeg', import.meta.url))
		});

		await expect(dialog).toHaveCount(0);
		await expect(page.getByLabel('Номер билета')).toHaveValue('1234567890123456');
		expect(sentBarcode).toBe('1234567890123456');
	});

	test('drops a screenshot read that finishes after the scanner was cancelled', async ({
		page,
		api
	}) => {
		let linkAttempts = 0;
		api.use({
			...loggedInAs(),
			'POST /me/ticket': () => {
				linkAttempts += 1;
				return problem('TICKET_NOT_FOUND', 404);
			}
		});
		let releaseDecoder = () => {};
		await page.route('**/*.wasm', (route) => {
			releaseDecoder = () => void route.continue();
		});
		await page.goto('/profile/ticket');

		const scan = page.getByRole('button', { name: 'Сканировать билет' });
		const dialog = page.getByRole('dialog', { name: 'Сканирование билета' });
		await scan.click();
		await dialog.locator('input[type="file"]').setInputFiles({
			name: 'ticket.jpg',
			mimeType: 'image/jpeg',
			buffer: readFileSync(new URL('../media/ticket-qr.mjpeg', import.meta.url))
		});
		await dialog.getByRole('button', { name: 'Отмена' }).click();
		await expect(dialog).toHaveCount(0);

		await scan.click();
		await expect(dialog).toBeVisible();
		releaseDecoder();
		await dialog.locator('input[type="file"]').setInputFiles({
			name: 'blank.png',
			mimeType: 'image/png',
			buffer: Buffer.from(BLANK_PNG, 'base64')
		});

		await expect(dialog.getByText('На изображении не нашлось кода')).toBeVisible();
		await expect(dialog).toBeVisible();
		expect(linkAttempts).toBe(0);
	});
});

test.describe('logging out', { tag: ['@critical', '@webkit'] }, () => {
	test('asks first, and cancelling keeps the session', async ({ page, api }) => {
		const logout = Promise.withResolvers<undefined>();
		api.use({
			...loggedInAs(),
			'POST /auth/logout': async () => {
				await logout.promise;
				return json({});
			}
		});
		await page.goto('/profile');

		await page.getByRole('main').getByRole('button', { name: 'Выйти' }).click();
		const confirm = page.getByRole('alertdialog', { name: 'Выйти из аккаунта?' });
		await expect(confirm).toBeVisible();

		await confirm.getByRole('button', { name: 'Отмена' }).click();
		await expect(confirm).toBeHidden();
		expect(api.countCalls('POST /auth/logout')).toBe(0);

		await page.getByRole('main').getByRole('button', { name: 'Выйти' }).click();
		try {
			await confirm.getByRole('button', { name: 'Выйти' }).click();
			await expect.poll(() => api.countCalls('POST /auth/logout')).toBe(1);
			await expect(confirm).toBeHidden();
			await expect(page).toHaveURL('/profile');
		} finally {
			logout.resolve(undefined);
		}

		await expect(page).toHaveURL('/');
	});
});

test.describe('diagnostics', () => {
	test('opens from five taps on the version line and copies a report', async ({ page, api }) => {
		await page.addInitScript(() => {
			navigator.clipboard.writeText = (text: string) => {
				(window as { copiedText?: string }).copiedText = text;
				return Promise.resolve();
			};
		});
		api.use(loggedInAs());
		await page.goto('/profile');

		const version = page.getByRole('button', { name: /Версия 1\.0\.0/ });
		await version.click({ clickCount: 4 });
		await expect(page.getByRole('dialog', { name: 'Диагностика' })).toHaveCount(0);
		await version.click();

		const dialog = page.getByRole('dialog', { name: 'Диагностика' });
		await expect(dialog).toContainText('Сервер доступен');
		await expect(dialog).toContainText('0123456');

		await dialog.getByRole('button', { name: 'Скопировать отчёт' }).click();
		await expect(page.getByText('Отчёт скопирован')).toBeVisible();
		const report = await page.evaluate(() => (window as { copiedText?: string }).copiedText);
		expect(report).toContain('Аккаунт: @ЛунныйЛис07');
		expect(report).toContain('Сборка целиком: 0123456789abcdef0123456789abcdef01234567');
	});
});

test.describe('avatar', () => {
	test('previews a new avatar from the refresh button and saves its seed', async ({
		page,
		api
	}) => {
		let patched: unknown;
		api.use({
			...loggedInAs(),
			'PATCH /me': (route) => {
				patched = route.request().postDataJSON() as unknown;
				return json({});
			}
		});
		await page.goto('/profile/account');
		await page.getByRole('button', { name: 'Редактировать' }).click();

		const dialog = page.getByRole('dialog', { name: 'Редактирование профиля' });
		const avatar = dialog.locator('img');
		const before = await avatar.getAttribute('src');

		await dialog.getByRole('button', { name: 'Другой аватар' }).click();
		await expect(avatar).not.toHaveAttribute('src', before ?? '');

		await dialog.getByRole('button', { name: 'Сохранить' }).click();
		await expect.poll(() => patched).toEqual({ avatarSeed: expect.stringMatching(/^[\w-]{12}$/) });
	});
});

test('account settings offer only configured providers for linking', async ({ page, api }) => {
	api.use({
		...loggedInAs(),
		'GET /config': json({ ...publicConfig, deployment: { ...deployment, socialProviders: ['vk'] } })
	});
	await page.goto('/profile/account');
	await expect(page.getByText('VK ID', { exact: true })).toBeVisible();
	await expect(page.getByRole('button', { name: 'Подключить', exact: true })).toHaveCount(1);
	await expect(page.getByText('Telegram', { exact: true })).toHaveCount(0);
});

test.describe('account dialogs start fresh on reopen', () => {
	test('edit profile drops an unsaved username', async ({ page, api }) => {
		api.use(loggedInAs());
		await page.goto('/profile/account');
		const dialog = page.getByRole('dialog', { name: 'Редактирование профиля' });
		const username = dialog.getByLabel('Имя пользователя');

		await page.getByRole('button', { name: 'Редактировать' }).click();
		await username.fill('ЯсныйСокол05');
		await page.keyboard.press('Escape');
		await expect(dialog).toBeHidden();

		await page.getByRole('button', { name: 'Редактировать' }).click();
		await expect(username).toHaveValue('ЛунныйЛис07');
	});

	test('a recent email code lets the user replace a forgotten password', async ({ page, api }) => {
		const newPassword = 'Visitor recovery passphrase';
		api.use({
			...loggedInAs({ email: 'visitor@example.org', hasPassword: true, canRecoverPassword: true }),
			'POST /me/password': (route) => {
				expect(route.request().postDataJSON()).toEqual({ newPassword });
				return { status: 204 };
			}
		});
		await page.goto('/profile/account');
		await page.getByRole('button', { name: 'Сменить пароль' }).click();
		const dialog = page.getByRole('dialog', { name: 'Изменение пароля' });
		await expect(dialog.getByText(/Старый пароль не нужен/)).toBeVisible();
		await expect(dialog.getByLabel('Старый пароль', { exact: true })).toHaveCount(0);
		const input = dialog.getByLabel('Новый пароль', { exact: true });
		await input.fill(newPassword);
		await input.press('Enter');
		await expect(dialog).toBeHidden();
		expect(api.countCalls('POST /me/password')).toBe(1);
	});

	test('expired recovery restores the current password field without losing the new password', async ({
		page,
		api
	}) => {
		const user = { email: 'visitor@example.org', hasPassword: true };
		const newPassword = 'Visitor recovery passphrase';
		api.use({
			...loggedInAs({ ...user, canRecoverPassword: true }),
			'POST /me/password': (route) => {
				expect(route.request().postDataJSON()).toEqual({ newPassword });
				api.use({
					...loggedInAs({ ...user, recentlyAuthenticated: false }),
					'POST /me/password': (retry) => {
						expect(retry.request().postDataJSON()).toEqual({
							newPassword,
							oldPassword: 'Previous visitor passphrase'
						});
						return { status: 204 };
					}
				});
				return problem('INCORRECT_PASSWORD', 400);
			}
		});
		await page.goto('/profile/account');
		await page.getByRole('button', { name: 'Сменить пароль' }).click();
		const dialog = page.getByRole('dialog', { name: 'Изменение пароля' });
		const input = dialog.getByLabel('Новый пароль', { exact: true });
		const old = dialog.getByLabel('Старый пароль', { exact: true });
		await input.fill(newPassword);
		await expect(old).toHaveCount(0);
		await input.press('Enter');
		await expect(old).toBeVisible();
		await expect(input).toHaveValue(newPassword);
		await old.fill('Previous visitor passphrase');
		await input.press('Enter');
		await expect(dialog).toBeHidden();
	});

	test('change password drops the typed password and its error', async ({ page, api }) => {
		api.use(loggedInAs({ email: 'visitor@example.org', hasPassword: true }));
		await page.goto('/profile/account');
		const dialog = page.getByRole('dialog', { name: 'Изменение пароля' });
		const newPassword = dialog.getByLabel('Новый пароль', { exact: true });

		await page.getByRole('button', { name: 'Сменить пароль' }).click();
		await newPassword.fill('short');
		await newPassword.press('Enter');
		await expect(dialog.getByText(/^Новый пароль должен быть/)).toBeVisible();
		await page.keyboard.press('Escape');
		await expect(dialog).toBeHidden();

		await page.getByRole('button', { name: 'Сменить пароль' }).click();
		await expect(newPassword).toHaveValue('');
		await expect(dialog.getByText(/^Новый пароль должен быть/)).toBeHidden();
	});

	test('change email returns to the address step', async ({ page, api }) => {
		api.use({ ...loggedInAs(), 'POST /me/email': json({}) });
		await page.goto('/profile/account');
		const dialog = page.getByRole('dialog', { name: 'Добавить почту' });
		const newEmail = dialog.getByLabel('Новая почта');

		await page.getByRole('button', { name: 'Добавить' }).click();
		await newEmail.fill('new@example.com');
		await newEmail.press('Enter');
		await expect(dialog.getByText('Код подтверждения', { exact: true })).toBeVisible();
		await page.keyboard.press('Escape');
		await expect(dialog).toBeHidden();

		await page.getByRole('button', { name: 'Добавить' }).click();
		await expect(newEmail).toBeEditable();
		await expect(newEmail).toHaveValue('');
	});
});
