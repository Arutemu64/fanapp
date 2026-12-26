import type { Page } from '@playwright/test';

import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';

import type {
	AwardQuestPointsRequest,
	FindQuestPlayersResponse,
	QuestPlayerResponse
} from '../../src/lib/api/generated/types.gen';

import { expect, json, loggedInAs, problem, test } from '../fixtures';
import { QUEST, QUEST_AWARDS, QUEST_HISTORY, questConfig, questPlayer } from '../mocks/quest';
import { savedCache } from '../support/cache';

const QUEST_QR = readFileSync(new URL('../media/quest-qr.png', import.meta.url));
const SCANNED_PLAYER: QuestPlayerResponse = { ...questPlayer(0, 240), number: 482913 };

async function scanQuestCode(page: Page) {
	await page.getByRole('button', { name: 'Сканировать код игрока' }).click();
	const dialog = page.getByRole('dialog', { name: 'Код игрока' });
	await dialog
		.locator('input[type="file"]')
		.setInputFiles({ name: 'badge.png', mimeType: 'image/png', buffer: QUEST_QR });
	await expect(dialog).toHaveCount(0);
}

const volunteer = () =>
	loggedInAs({ role: 'volunteer', username: 'ЛовкийСтраж12', permissions: ['quest:award'] });

test.describe('quest', { tag: ['@critical', '@webkit'] }, () => {
	test('a player sees their score, code and place', async ({ page, api }) => {
		api.use({
			...questConfig(),
			...loggedInAs(),
			'GET /quest': json(QUEST),
			'GET /quest/history': json(QUEST_HISTORY)
		});

		await page.goto('/profile');
		await expect(page.getByRole('link', { name: /Квест/ })).toContainText('35 баллов');

		await page.getByRole('link', { name: /Квест/ }).click();
		await expect(page).toHaveURL('/profile/quest');
		const badge = page.getByRole('tabpanel', { name: 'Бейдж' });
		await expect(badge.getByRole('img', { name: 'QR-код игрока @ЛунныйЛис07' })).toBeVisible();
		await expect(badge).toContainText(/Баллы\s*35/);
		await expect(badge).toContainText(/Место\s*23/);

		await page.getByRole('tab', { name: 'Лидеры' }).click();
		await expect(page.getByRole('img', { name: 'QR-код игрока @ЛунныйЛис07' })).toHaveCount(0);
		await expect(page.getByRole('listitem')).toHaveCount(11);
		await expect(page.locator('li[aria-current="true"]')).toContainText('@ЛунныйЛис07');
	});

	test('a failed score load shows its reference and retry on the badge tab', async ({
		page,
		api
	}) => {
		const requestId = 'a'.repeat(128);
		api.use({
			...questConfig(),
			...loggedInAs(),
			'GET /quest': problem('INTERNAL_ERROR', 500, { requestId }),
			'GET /quest/history': json(QUEST_HISTORY)
		});

		await page.goto('/profile/quest');
		const badge = page.getByRole('tabpanel', { name: 'Бейдж' });
		await expect(badge.getByRole('img', { name: 'QR-код игрока @ЛунныйЛис07' })).toBeVisible();
		const reference = badge.getByText(requestId, { exact: true });
		// A background refetch can replace the error panel during the scroll.
		await expect(async () => {
			await reference.scrollIntoViewIfNeeded({ timeout: 1000 });
			await expect(reference).toBeInViewport({ ratio: 1, timeout: 1000 });
		}).toPass({ timeout: 5000 });
		await expect(badge.getByRole('button', { name: 'Попробовать снова' })).toBeVisible();
	});

	test('offline, the saved score and history stay on screen', async ({ page, api }) => {
		api.use({
			...questConfig(),
			...loggedInAs(),
			'GET /quest': json(QUEST),
			'GET /quest/history': json(QUEST_HISTORY)
		});
		await page.clock.install();
		await page.goto('/profile/quest');
		const badge = page.getByRole('tabpanel', { name: 'Бейдж' });
		await expect(badge.locator('dl')).toContainText(/Баллы\s*35/);

		api.use({ 'GET /debug/health': (route) => route.abort() });
		await page.evaluate(() => window.dispatchEvent(new Event('offline')));

		await expect(badge.getByText(/Синхронизировано сегодня/)).toBeVisible();
		await expect(badge.locator('dl')).toContainText(/Баллы\s*35/);

		await page.getByRole('tab', { name: 'Лидеры' }).click();
		const leaderboard = page.getByRole('tabpanel', { name: 'Лидеры' });
		await expect(leaderboard.getByText(/Обновлено сегодня/)).toBeVisible();
		await expect(leaderboard.getByText('Показаны сохранённые баллы и места.')).toHaveCount(0);
		await page.clock.fastForward('31:00');
		await expect(leaderboard.getByText(/Показаны сохранённые баллы и места\./)).toBeVisible();
		await expect(leaderboard.locator('li[aria-current="true"]')).toContainText('@ЛунныйЛис07');

		await page.getByRole('tab', { name: 'История' }).click();
		const history = page.getByRole('tabpanel', { name: 'История' });
		await expect(history.getByRole('listitem')).toHaveCount(3);
	});

	test('a player sees the awards they received', async ({ page, api }) => {
		api.use({
			...questConfig(),
			...loggedInAs(),
			'GET /quest': json(QUEST),
			'GET /quest/history': json(QUEST_HISTORY)
		});

		await page.goto('/profile/quest');
		await page.getByRole('tab', { name: 'История' }).click();

		const panel = page.getByRole('tabpanel', { name: 'История' });
		await expect(panel.getByRole('listitem')).toHaveCount(3);
		await expect(panel.getByRole('listitem').first()).toContainText('Косплей-фотозона');
		await expect(panel.getByRole('listitem').last()).toContainText('Отменено');
	});

	test('the quest row is hidden while the quest is off', async ({ page, api }) => {
		api.use(loggedInAs());

		await page.goto('/profile');
		await expect(page.getByRole('link', { name: 'Билет' })).toBeVisible();
		await expect(page.getByRole('link', { name: /Квест/ })).toHaveCount(0);
	});

	test('a volunteer finds a player and awards points', async ({ page, api }) => {
		let awarded: AwardQuestPointsRequest | undefined;
		const player = questPlayer(0, 240);
		api.use({
			...questConfig(),
			...volunteer(),
			'GET /quest/awards': json(QUEST_AWARDS),
			'GET /quest/players': json<FindQuestPlayersResponse>({ players: [player] }),
			'POST /quest/awards': (route) => {
				awarded = route.request().postDataJSON() as AwardQuestPointsRequest;
				return json({ awardId: awarded.awardId }, 201);
			}
		});

		await page.goto('/tools');
		await expect(page.getByRole('link', { name: /Квест/ })).toBeVisible();
		await expect(page.getByRole('link', { name: /Пользователи/ })).toHaveCount(0);

		await page.getByRole('link', { name: /Квест/ }).click();
		await page.getByLabel('Или найди по имени пользователя').fill('Рыж');
		await page.getByRole('button', { name: /@РыжийКот09/ }).click();
		await page.getByLabel('Баллы').fill('15');
		await page.getByLabel('За что').fill('Викторина');
		await page.getByRole('button', { name: 'Начислить' }).click();

		await expect(page.getByText('@РыжийКот09: +15 баллов')).toBeVisible();
		expect(awarded).toMatchObject({ userNumber: player.number, amount: 15, message: 'Викторина' });

		await expect(page.getByRole('button', { name: 'Сканировать код игрока' })).toBeFocused();
		await page.getByLabel('Или найди по имени пользователя').fill('Рыж');
		await page.getByRole('button', { name: /@РыжийКот09/ }).click();
		await expect(page.getByLabel('Баллы')).toHaveValue('15');
		await expect(page.getByLabel('За что')).toHaveValue('Викторина');
	});

	test('a scanned code looks the player up by their number', async ({ page, api }) => {
		api.use({
			...questConfig(),
			...volunteer(),
			'GET /quest/awards': json(QUEST_AWARDS),
			'GET /quest/players/482913': json(SCANNED_PLAYER)
		});

		await page.goto('/tools/quest');
		await scanQuestCode(page);

		await expect(page.getByRole('heading', { name: '@РыжийКот09' })).toBeVisible();
		expect(api.countCalls('GET /quest/players/482913')).toBe(1);
	});

	test('offline, a scanned code queues the award by number', async ({ page, api }) => {
		const sent: AwardQuestPointsRequest[] = [];
		api.use({
			...questConfig(),
			...volunteer(),
			'GET /quest/awards': json(QUEST_AWARDS),
			'GET /quest/players/482913': json(SCANNED_PLAYER),
			'POST /quest/awards': (route) => {
				const body = route.request().postDataJSON() as AwardQuestPointsRequest;
				sent.push(body);
				return json({ awardId: body.awardId }, 201);
			}
		});
		await page.goto('/tools/quest');
		await expect(page.getByRole('button', { name: 'Сканировать код игрока' })).toBeVisible();
		await expect(page.getByText('Нашла все пасхалки на карте')).toBeVisible();
		await expect.poll(() => savedCache(page)).toContain('Косплей-фотозона');
		await api.goOffline(page);
		await expect(page.getByRole('status').getByText('Нет связи с сервером')).toBeAttached();

		await scanQuestCode(page);
		await expect(page.getByRole('heading', { name: 'Игрок с ID 482913' })).toBeVisible();
		await page.getByLabel('Баллы').fill('15');
		await page.getByLabel('За что').fill('Викторина');
		await page.getByRole('button', { name: 'Начислить' }).click();
		await expect(page.getByText('Начислим, когда появится связь')).toBeVisible({
			timeout: 10_000
		});

		expect(api.countCalls('POST /quest/awards')).toBe(0);
		api.reconnect();
		await page.getByRole('button', { name: 'Повторить' }).click();

		await expect(page.getByText('Отложенные баллы начислены')).toBeVisible();
		expect(api.countCalls('POST /quest/awards')).toBe(1);
		expect(sent).toMatchObject([{ userNumber: 482913, amount: 15, message: 'Викторина' }]);
	});

	test('an amount above the cap is refused before sending', async ({ page, api }) => {
		api.use({
			...questConfig(),
			...volunteer(),
			'GET /quest/awards': json(QUEST_AWARDS),
			'GET /quest/players': json<FindQuestPlayersResponse>({ players: [questPlayer(0, 240)] })
		});

		await page.goto('/tools/quest');
		await page.getByLabel('Или найди по имени пользователя').fill('Рыж');
		await page.getByRole('button', { name: /@РыжийКот09/ }).click();
		await page.getByLabel('Баллы').fill('500');
		await page.getByLabel('За что').fill('Опечатка');
		await page.getByRole('button', { name: 'Начислить' }).click();

		await expect(page.getByText('Введи целое число от 1 до 100')).toBeVisible();
		await expect(page.getByLabel('Баллы')).toBeFocused();
		expect(api.countCalls('POST /quest/awards')).toBe(0);
	});

	test('a field the server refuses gets the focus', async ({ page, api }) => {
		api.use({
			...questConfig(),
			...volunteer(),
			'GET /quest/awards': json(QUEST_AWARDS),
			'GET /quest/players': json<FindQuestPlayersResponse>({ players: [questPlayer(0, 240)] }),
			'POST /quest/awards': problem('VALIDATION_ERROR', 400, {
				errors: { message: ['The field Message must be a string with a maximum length of 200.'] }
			})
		});

		await page.goto('/tools/quest');
		await page.getByLabel('Или найди по имени пользователя').fill('Рыж');
		await page.getByRole('button', { name: /@РыжийКот09/ }).click();
		await page.getByLabel('Баллы').fill('15');
		await page.getByLabel('За что').fill('Викторина');
		await page.getByRole('button', { name: 'Начислить' }).click();

		await expect(page.getByLabel('За что')).toBeFocused();
		await expect(page.getByLabel('За что')).toHaveAttribute('aria-invalid', 'true');
		await expect(page.getByText('Неверный формат')).toBeVisible();
	});

	test('closes the confirmation dialog after cancelling an award', async ({ page, api }) => {
		const award = QUEST_AWARDS.awards[0];
		assert(award, 'Expected a cancellable award fixture');
		api.use({
			...questConfig(),
			...volunteer(),
			'GET /quest/awards': json(QUEST_AWARDS),
			[`POST /quest/awards/${award.id}/cancel`]: json({}, 204)
		});

		await page.goto('/tools/quest');
		await page.getByRole('button', { name: 'Отменить', exact: true }).click();
		const dialog = page.getByRole('alertdialog', { name: 'Отменить начисление?' });
		await expect(dialog).toBeVisible();

		await dialog.getByRole('button', { name: 'Отменить начисление' }).click();
		await expect(dialog).toBeHidden();
		await expect(page.getByText('Начисление отменено')).toBeVisible();
		expect(api.countCalls(`POST /quest/awards/${award.id}/cancel`)).toBe(1);
	});
});
