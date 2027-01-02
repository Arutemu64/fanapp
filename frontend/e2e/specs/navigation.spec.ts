import { expect, json, loggedInAs, organizer, test } from '../fixtures';

test.describe('header navigation', { tag: '@desktop' }, () => {
	for (const [path, title] of [
		['/tools', 'Инструменты'],
		['/feedback', 'Обратная связь']
	] as const) {
		test(`direct entry to ${path} returns to profile`, async ({ page, api }) => {
			api.use(organizer());
			await page.goto(path);
			await expect(
				page.getByRole('banner').getByRole('heading', { level: 1, name: title })
			).toBeVisible();
			await expect(page.getByRole('heading', { level: 1 })).toHaveCount(1);
			await expect(page).toHaveTitle(title + ' · ФАН ФАН');
			await page.getByRole('banner').getByRole('link', { name: 'Назад в профиль' }).click();
			await expect(page).toHaveURL('/profile');
		});
	}

	test('browser Back restores the notification entry’s origin', async ({ page, api }) => {
		api.use(loggedInAs());
		await page.goto('/feedback');
		const header = page.getByRole('banner');
		await header.getByRole('link', { name: /Открыть уведомления/ }).click();
		await expect(page).toHaveURL('/notifications');
		await page
			.getByRole('navigation', { name: 'Разделы' })
			.getByRole('link', { name: 'Карта' })
			.click();
		await expect(page).toHaveURL('/map');
		await page.goBack();
		await expect(page).toHaveURL('/notifications');
		const back = header.getByRole('link', { name: 'Назад', exact: true });
		await expect(back).toHaveAttribute('href', /\/feedback$/);
		await back.click();
		await expect(page).toHaveURL('/feedback');
	});

	test('notifications return to the bell origin or home on direct entry', async ({ page, api }) => {
		api.use(loggedInAs());
		await page.goto('/feedback');
		const header = page.getByRole('banner');
		await header.getByRole('link', { name: /Открыть уведомления/ }).click();
		await expect(page).toHaveURL('/notifications');
		await header.getByRole('link', { name: 'Назад', exact: true }).click();
		await expect(page).toHaveURL('/feedback');
		await page.goto('/notifications');
		await header.getByRole('link', { name: 'На главную' }).click();
		await expect(page).toHaveURL('/');
	});
});

test('navigation and the page remain usable with 200% text', async ({ page }) => {
	await page.goto('/map');
	const nav = page.getByRole('navigation', { name: 'Разделы' });
	await expect(nav.getByRole('link', { name: 'Карта' })).toHaveAttribute('aria-current', 'page');
	await page.addStyleTag({ content: 'html {font-size:200% !important}' });
	await expect
		.poll(() =>
			page.evaluate(
				() => document.documentElement.scrollWidth <= document.documentElement.clientWidth
			)
		)
		.toBe(true);
	for (const link of await nav.getByRole('link').all()) {
		await expect(link).toBeVisible();
		await expect.poll(() => link.evaluate((el) => el.scrollWidth <= el.clientWidth + 1)).toBe(true);
	}
	await nav.getByRole('link', { name: 'Главная' }).click();
	await page.getByRole('link', { name: /Ярмарка/ }).click();
	await expect(nav.getByRole('link', { name: 'Главная' })).toHaveAttribute(
		'aria-current',
		'location'
	);
	await expect(page.getByRole('main')).toBeFocused();
});

for (const [path, name] of [
	['/profile/notifications', 'Настройки уведомлений'],
	['/schedule/changes', 'Изменения программы'],
	['/tools/users', 'Пользователи']
] as const) {
	test(`keeps the full navbar title on narrow screens at ${path}`, async ({ page, api }) => {
		api.use({
			...organizer(),
			'GET /schedule/changes': json({ scheduleChanges: [], nextCursor: null }),
			'GET /users': json({ users: [], nextCursor: null })
		});
		await page.setViewportSize({ width: 320, height: 568 });
		await page.goto(path);
		const header = page.getByRole('banner');
		const title = header.getByRole('heading', { level: 1, name });
		await expect(title).toBeVisible();
		await expect(header).toHaveCSS('position', 'sticky');
		await expect(page.getByRole('heading', { level: 1 })).toHaveCount(1);
		await page.addStyleTag({ content: 'html { font-size: 200%; }' });
		await expect(header).toHaveCSS('position', 'static');
		await expect(title).toBeInViewport({ ratio: 1 });
		expect(
			await title.evaluate(
				(el) => el.scrollWidth <= el.clientWidth && el.scrollHeight <= el.clientHeight
			)
		).toBe(true);
	});
}

test('shows the full guide title in the navbar at 200% text size', async ({ page }) => {
	await page.setViewportSize({ width: 320, height: 568 });
	await page.goto('/guide/authors');
	await page.addStyleTag({ content: 'html { font-size: 200%; }' });
	const header = page.getByRole('banner');
	const title = header.getByRole('heading', { level: 1 });
	await expect(header).toHaveCSS('position', 'static');
	await expect(page.getByRole('heading', { level: 1 })).toHaveCount(1);
	await expect(title).toHaveText('Аллея авторов и косплееров');
	expect(
		await title.evaluate(
			(el) => el.scrollHeight <= el.clientHeight && el.scrollWidth <= el.clientWidth
		)
	).toBe(true);
});

test(
	'fits the selected desktop voting label at a 13px minimum font size',
	{ tag: '@desktop' },
	async ({ page, api }) => {
		api.use({ 'GET /voting/nominations': json({ nominations: [] }) });
		await page.setViewportSize({ width: 844, height: 700 });
		await page.goto('/voting');
		await page.addStyleTag({
			content: '.text-nav-label { font-size: max(13px, var(--text-nav-label)); }'
		});
		const voting = page
			.getByRole('navigation', { name: 'Разделы' })
			.getByRole('link', { name: 'Голосование' });
		await expect(voting).toHaveAttribute('aria-current', 'page');
		const label = voting.getByText('Голосование', { exact: true });
		const fits = await label.evaluate(async (element) => {
			await document.fonts.ready;
			const bounds = element.getBoundingClientRect();
			const text = document.createRange();
			text.selectNodeContents(element);
			const { left, right } = text.getBoundingClientRect();
			return text.getClientRects().length === 1 && left >= bounds.left && right <= bounds.right;
		});
		expect(fits).toBe(true);
	}
);

test(
	'scrolls the sidebar to the final link on a short screen',
	{ tag: '@desktop' },
	async ({ page }) => {
		await page.setViewportSize({ width: 844, height: 256 });
		await page.goto('/guide/authors');
		const nav = page.getByRole('navigation', { name: 'Разделы' });
		await nav.getByRole('link', { name: 'Голосование' }).focus();
		await page.keyboard.press('Tab');
		const profile = nav.getByRole('link', { name: 'Профиль' });
		await expect(profile).toBeFocused();
		await expect(profile).toBeInViewport({ ratio: 1 });
		expect(
			await nav.getByRole('link', { name: 'Профиль' }).evaluate((el) => el.parentElement?.scrollTop)
		).toBeGreaterThan(0);
	}
);

test('switching tabs restores scroll and reselecting the tab returns to the top', async ({
	page
}) => {
	await page.goto('/schedule');
	await expect(page.getByRole('searchbox', { name: 'Поиск по программе' })).toBeVisible();
	const nav = page.getByRole('navigation', { name: 'Разделы' });
	const schedule = nav.getByRole('link', { name: 'Программа' });
	await page.addStyleTag({ content: 'html { overflow-anchor: none } main { min-height: 200vh }' });
	const scrollTop = () => page.evaluate(() => window.scrollY);
	await page.evaluate(() => window.scrollTo(0, 400));
	await expect.poll(scrollTop).toBe(400);
	await nav.getByRole('link', { name: 'Карта' }).click();
	await expect.poll(scrollTop).toBe(0);
	await schedule.click();
	await expect.poll(scrollTop).toBe(400);
	await schedule.click();
	await expect.poll(scrollTop).toBe(0);
});

test('keeps schedule search usable offline and refreshes on reconnect', async ({
	page,
	context,
	api
}) => {
	await page.goto('/schedule');
	const search = page.getByRole('searchbox', { name: 'Поиск по программе' });
	await expect(search).toBeVisible();
	await context.setOffline(true);
	await expect(page.getByText('Нет интернета')).toBeVisible();
	await search.fill('anime');
	await expect(page).toHaveURL('/schedule?q=anime');
	await page.getByRole('button', { name: 'Очистить поиск' }).click();
	await expect(page).toHaveURL('/schedule');
	const reads = api.countCalls('GET /schedule');
	await context.setOffline(false);
	await expect.poll(() => api.countCalls('GET /schedule')).toBeGreaterThan(reads);
	await expect(search).toHaveValue('');
});
