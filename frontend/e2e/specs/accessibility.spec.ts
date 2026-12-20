import type { Page } from '@playwright/test';

import type {
	GetVotingNominationResponse,
	GetVotingStatusResponse,
	ListVotingNominationsResponse
} from '../../src/lib/api/generated/types.gen';

import { expect, json, loggedInAs, organizer, test } from '../fixtures';

async function settleHomeCountdown(page: Page): Promise<void> {
	await page.waitForFunction(() => {
		const cells = Array.from(document.querySelectorAll('.countdown-cell'));
		return cells.every((cell) => getComputedStyle(cell).opacity === '1');
	});
}

const COLOR_SCHEMES = ['light', 'dark'] as const;

const HERO = 'section[aria-labelledby="hero-heading"]';

test.describe('accessibility (axe)', { tag: '@a11y' }, () => {
	test.use({ contextOptions: { reducedMotion: 'reduce' } });

	for (const colorScheme of COLOR_SCHEMES) {
		test.describe(`${colorScheme} theme`, () => {
			test.use({ colorScheme });

			test('home has no WCAG A/AA violations for a guest', async ({ page, expectAccessible }) => {
				await page.goto('/');
				await expect(page.getByRole('heading', { level: 1, name: 'ФАН ФАН' })).toBeVisible();
				await settleHomeCountdown(page);

				await expectAccessible({ contrastCheckedByHand: [HERO] });
			});

			test('home has no WCAG A/AA violations for a logged-in visitor', async ({
				page,
				api,
				expectAccessible
			}) => {
				api.use(loggedInAs());
				await page.goto('/');
				await expect(page.locator('#app-splash')).toHaveCount(0);
				await settleHomeCountdown(page);

				await expectAccessible({ contrastCheckedByHand: [HERO] });
			});

			test('the open voting list has no WCAG A/AA violations', async ({
				page,
				api,
				expectAccessible
			}) => {
				api.use({
					'GET /voting/status': json<GetVotingStatusResponse>({
						canVote: true,
						status: 'open',
						votingStartsAt: null,
						votingEndsAt: null
					}),
					'GET /voting/nominations': json<ListVotingNominationsResponse>({
						nominations: [
							{
								id: '01890000-0000-7000-8000-0000000000aa',
								code: 'best-cosplay',
								title: 'Лучший косплей',
								worksUrl: null,
								participantsCount: 3,
								userVote: null
							}
						]
					})
				});
				await page.goto('/voting');
				await expect(page.getByText('Лучший косплей')).toBeVisible();

				await expectAccessible();
			});

			test('an open nomination ballot has no WCAG A/AA violations', async ({
				page,
				api,
				expectAccessible
			}) => {
				api.use(loggedInAs());
				api.use({
					'GET /voting/status': json<GetVotingStatusResponse>({
						canVote: true,
						status: 'open',
						votingStartsAt: null,
						votingEndsAt: null
					}),
					'GET /voting/nominations/best-cosplay': json<GetVotingNominationResponse>({
						id: '01890000-0000-7000-8000-0000000000b1',
						code: 'best-cosplay',
						title: 'Лучший косплей',
						worksUrl: null,
						participantsCount: 2,
						userVote: null,
						participants: [
							{
								id: '01890000-0000-7000-8000-0000000000c1',
								title: 'Косплей на Аи-тян',
								votingNumber: 1,
								votesCount: 3,
								userVote: null
							},
							{
								id: '01890000-0000-7000-8000-0000000000c2',
								title: 'Косплей на Мику',
								votingNumber: null,
								votesCount: 0,
								userVote: null
							}
						]
					})
				});
				await page.goto('/voting/best-cosplay');
				await expect(
					page.getByRole('button', { name: 'Голосовать за Косплей на Аи-тян' })
				).toBeVisible();

				await expectAccessible();
			});

			test('the profile hub has no WCAG A/AA violations for a guest', async ({
				page,
				expectAccessible
			}) => {
				await page.goto('/profile');
				await expect(page.getByRole('main').getByRole('link', { name: 'Войти' })).toBeVisible();

				await expectAccessible();
			});

			test('the profile hub has no WCAG A/AA violations for an organizer', async ({
				page,
				api,
				expectAccessible
			}) => {
				api.use(organizer());
				await page.goto('/profile');
				await expect(page.getByRole('link', { name: 'Инструменты' })).toBeVisible();

				await expectAccessible();
			});
		});
	}
});
