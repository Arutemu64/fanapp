import { expect, json, organizer, test } from '../fixtures';

test.describe('organizer tools', { tag: '@critical' }, () => {
	test('a guest is bounced to login', async ({ page }) => {
		await page.goto('/tools');

		await expect(page).toHaveURL(/\/login\?/);
		await expect(page.getByRole('heading', { level: 1, name: 'Вход' })).toBeVisible();
	});

	test('correcting the start clears the end error and both sections save together', async ({
		page,
		api
	}) => {
		let payload: unknown;
		api.use({
			...organizer(),
			'GET /settings': json({
				festivalStartsAt: '2027-04-01T09:00:00Z',
				festivalEndsAt: '2027-04-01T19:00:00Z',
				festEngineEnabled: true,
				questEnabled: true,
				questMaxAward: 100,
				questCancelWindowMinutes: 10
			}),
			'PATCH /settings': (route) => {
				payload = route.request().postDataJSON();
				return { status: 204 };
			}
		});
		await page.goto('/tools/settings');
		await page.getByRole('switch', { name: 'Обновлять программу из FestEngine' }).click();
		const start = page.getByLabel('Начало фестиваля');
		const end = page.getByLabel('Конец фестиваля');
		await end.fill(await start.inputValue());
		await end.blur();
		const error = page.getByText('Конец фестиваля должен быть позже начала');
		await expect(error).toBeVisible();
		await start.fill('2027-03-31T12:00');
		await expect(error).toBeHidden();
		await page.getByRole('spinbutton', { name: 'Максимум баллов за одно начисление' }).fill('50');
		const save = page.getByRole('button', { name: 'Сохранить', exact: true });
		await save.click();
		await expect(page.getByText('Настройки фестиваля сохранены')).toBeVisible();
		await expect(save).toBeDisabled();
		expect(api.countCalls('PATCH /settings')).toBe(1);
		expect(payload).toMatchObject({
			festEngineEnabled: false,
			questMaxAward: 50,
			festivalStartsAt: expect.stringMatching(/^2027-03-31T/)
		});
	});
});
