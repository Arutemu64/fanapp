import { expect, test } from '../fixtures';

test.describe('organizer tools', { tag: '@critical' }, () => {
	test('a guest is bounced to login', async ({ page }) => {
		await page.goto('/tools');

		await expect(page).toHaveURL(/\/login\?/);
		await expect(page.getByRole('heading', { level: 1, name: 'Вход' })).toBeVisible();
	});
});
