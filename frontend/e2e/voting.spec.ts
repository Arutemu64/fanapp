import type {
	GetVotingNominationResponse,
	GetVotingStatusResponse
} from '../src/lib/api/generated/index.js';

import { guestApi, readSavedCache } from './api';
import { expect, test } from './browser';
import { visitor } from './data';
import { inspect } from './inspect';

const status: GetVotingStatusResponse = {
	canVote: true,
	status: 'open',
	votingStartsAt: null,
	votingEndsAt: null
};
const nomination = {
	id: 'cosplay',
	title: 'Лучший косплей',
	code: 'best-cosplay',
	participantsCount: 2,
	worksUrl: null,
	userVote: null
};
function ballot(voted: boolean): GetVotingNominationResponse {
	return {
		...nomination,
		userVote: voted ? { id: 'vote', participantId: 'ai' } : null,
		participants: [
			{
				id: 'ai',
				title: 'Косплей на Аи-тян',
				votingNumber: 1,
				votesCount: voted ? 1 : 0,
				userVote: voted ? { id: 'vote' } : null
			},
			{ id: 'miku', title: 'Косплей на Мику', votingNumber: 2, votesCount: 0, userVote: null }
		]
	};
}

test.beforeEach(async ({ page }) => {
	await guestApi(page);
	await page.route('**/api/me', (r) => r.fulfill({ json: visitor }));
	await page.route('**/api/voting/status', (r) => r.fulfill({ json: status }));
	await page.route('**/api/voting/nominations', (r) =>
		r.fulfill({ json: { nominations: [nomination] } })
	);
});

test('keeps two title lines sticky and scrolls longer titles away', async ({ page }) => {
	const title = 'Лучший групповой косплей по мотивам аниме и манги';
	await page.route('**/api/voting/nominations/best-cosplay', (route) =>
		route.fulfill({ json: { ...ballot(false), title } })
	);
	await page.setViewportSize({ width: 320, height: 640 });
	await page.goto('/voting/best-cosplay');
	const header = page.getByRole('banner');
	const heading = header.getByRole('heading', { level: 1, name: title });
	await expect(heading).toBeVisible();
	await page.evaluate(() => document.fonts.ready);
	const lines = () =>
		heading.evaluate((el) =>
			Math.round(
				el.getBoundingClientRect().height / Number.parseFloat(getComputedStyle(el).lineHeight)
			)
		);
	await expect.poll(lines).toBeGreaterThan(2);
	await expect(header).toHaveCSS('position', 'static');
	await expect(heading).toHaveText(title);
	await page.setViewportSize({ width: 500, height: 640 });
	await expect.poll(lines).toBe(2);
	await expect(header).toHaveCSS('position', 'sticky');
});

test('opens the ballot, holds a counted vote through refresh and cancels while filtered', async ({
	page
}) => {
	const refresh = Promise.withResolvers<undefined>();
	let voted = false;
	const writes: string[] = [];
	await page.route('**/api/voting/nominations/best-cosplay', async (r) => {
		if (voted) await refresh.promise;
		await r.fulfill({ json: ballot(voted) });
	});
	await page.route('**/api/voting/votes', (r) => {
		expect(r.request().postDataJSON()).toEqual({ participantId: 'ai' });
		writes.push(r.request().method());
		voted = true;
		return r.fulfill({ status: 201, json: { voteId: 'vote' } });
	});
	await page.route('**/api/voting/votes/vote', (r) => {
		writes.push(r.request().method());
		voted = false;
		return r.fulfill({ status: 204 });
	});
	await page.goto('/voting');
	const link = page.getByRole('link', { name: nomination.title });
	await expect(link).toBeVisible();
	await inspect(page, 'voting');
	await link.click();
	await expect(
		page.getByRole('banner').getByRole('heading', { level: 1, name: nomination.title })
	).toBeVisible();
	await expect(page.getByRole('heading', { level: 1 })).toHaveCount(1);
	const vote = page.getByRole('button', { name: 'Голосовать за Косплей на Аи-тян' });
	await expect(vote).toBeEnabled();
	await inspect(page, 'ballot');
	try {
		await vote.click();
		await expect.poll(() => voted).toBe(true);
		await expect(page.getByText('1 голос', { exact: true })).toBeVisible();
		await expect(vote).toBeDisabled();
	} finally {
		refresh.resolve(undefined);
	}
	await expect(page.getByText('Голос учтён')).toBeVisible();
	await expect(page.getByText('Твой голос')).toBeVisible();
	await page.getByRole('searchbox', { name: 'Поиск участников в номинации' }).fill('Мику');
	await expect(page.getByText('Показано 1 из 2')).toBeVisible();
	await page.getByRole('button', { name: 'Отменить голос' }).click();
	await expect(page.getByText('Голос отменён')).toBeVisible();
	await expect(page.getByRole('button', { name: 'Голосовать за Косплей на Мику' })).toBeEnabled();
	expect(writes).toEqual(['POST', 'DELETE']);
});

test('losing a vote response hides the ballot and never queues or retries the vote', async ({
	page,
	context
}) => {
	let attempts = 0;
	await page.route('**/api/voting/nominations/best-cosplay', (r) =>
		r.fulfill({ json: ballot(false) })
	);
	await page.route('**/api/voting/votes', async (r) => {
		attempts++;
		await context.setOffline(true);
		await r.abort();
	});
	await page.goto('/voting/best-cosplay');
	const vote = page.getByRole('button', { name: 'Голосовать за Косплей на Аи-тян' });
	await expect.poll(() => readSavedCache(page)).toContain('Anya');
	await vote.click();
	await expect(page.getByText('Раздел доступен только онлайн')).toBeVisible();
	await expect(vote).toHaveCount(0);
	expect(await readSavedCache(page)).not.toMatch(/addVote|best-cosplay|votingStatus/i);
	await context.setOffline(false);
	await expect(vote).toBeEnabled();
	await page.reload();
	await expect(vote).toBeEnabled();
	expect(attempts).toBe(1);
});

test('a closed election explains why voting is unavailable', async ({ page }) => {
	await page.route('**/api/voting/status', (r) =>
		r.fulfill({ json: { ...status, canVote: false, status: 'disabled' } })
	);
	await page.goto('/voting');
	await expect(page.getByText('Голосование сейчас закрыто.')).toBeVisible();
});
