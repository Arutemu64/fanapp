import type {
	GetVotingStatusResponse,
	ListVotingNominationsResponse,
	NominationVotingResponse
} from '../../src/lib/api/generated/types.gen';

import { expect, json, test } from '../fixtures';

const CLOSED: GetVotingStatusResponse = {
	canVote: false,
	status: 'disabled',
	votingStartsAt: null,
	votingEndsAt: null
};

const OPEN: GetVotingStatusResponse = {
	canVote: true,
	status: 'open',
	votingStartsAt: null,
	votingEndsAt: null
};

const NOMINATION: NominationVotingResponse = {
	id: '01890000-0000-7000-8000-0000000000aa',
	code: 'best-cosplay',
	title: 'Лучший косплей',
	worksUrl: null,
	participantsCount: 3,
	userVote: null
};

test.describe('voting', { tag: ['@critical', '@webkit'] }, () => {
	test('shows the closed banner when voting is disabled', async ({ page, api }) => {
		api.use({
			'GET /voting/status': json(CLOSED),
			'GET /voting/nominations': json<ListVotingNominationsResponse>({
				nominations: []
			})
		});
		await page.goto('/voting');

		await expect(page.getByText('Голосование сейчас закрыто.')).toBeVisible();
	});

	test('lists nominations when voting is open', async ({ page, api }) => {
		api.use({
			'GET /voting/status': json(OPEN),
			'GET /voting/nominations': json<ListVotingNominationsResponse>({
				nominations: [NOMINATION]
			})
		});
		await page.goto('/voting');

		await expect(page.getByText('Лучший косплей')).toBeVisible();
		await expect(page.getByText('Голосование сейчас закрыто.')).toHaveCount(0);
	});
});
