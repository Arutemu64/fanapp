import type { Route } from '@playwright/test';

import type {
	GetVotingDashboardResponse,
	UpdateNominationData,
	VotingDashboardNominationResponse
} from '../../src/lib/api/generated/types.gen';

import { expect, json, organizer, problem, test } from '../fixtures';

const SOLO: VotingDashboardNominationResponse = {
	id: '01890000-0000-7000-8000-0000000000c1',
	code: 'A1',
	title: 'Косплей-соло',
	isVotable: true,
	totalVotes: 12,
	leader: {
		participantId: '01890000-0000-7000-8000-0000000000d1',
		title: 'Рем — Re:Zero',
		votesCount: 7
	}
};

const KARAOKE: VotingDashboardNominationResponse = {
	id: '01890000-0000-7000-8000-0000000000c2',
	code: 'B2',
	title: 'Караоке',
	isVotable: false,
	totalVotes: 0,
	leader: null
};

function dashboard(nominations: VotingDashboardNominationResponse[]): GetVotingDashboardResponse {
	return { votingStartsAt: null, votingEndsAt: null, contestPoolSize: 4, nominations };
}

test.describe('organizer voting tool', () => {
	test('keeps the voting period locked with a legacy config', async ({ page, api }) => {
		api.use({
			...organizer(),
			'GET /voting/dashboard': json(dashboard([SOLO])),
			'GET /config': json({
				festivalStartsAt: '2027-04-01T09:00:00Z',
				festivalEndsAt: '2027-04-01T19:00:00Z',
				questEnabled: false,
				questMaxAward: 100,
				scheduleChangeoverSeconds: 30
			})
		});
		await page.goto('/tools/voting');

		await expect(page.getByText(/Не удалось узнать часовой пояс фестиваля/)).toBeVisible();
		await expect(page.locator('input[type="datetime-local"]')).toHaveCount(0);
		await expect(page.getByRole('switch', { name: 'Косплей-соло' })).toBeEnabled();
	});

	test('switches a nomination into voting', async ({ page, api }) => {
		let karaoke = KARAOKE;
		const patches: UpdateNominationData['body'][] = [];
		api.use({
			...organizer(),
			'GET /voting/dashboard': () => json(dashboard([SOLO, karaoke])),
			[`PATCH /voting/nominations/${KARAOKE.id}`]: (route: Route) => {
				const body = route.request().postDataJSON() as UpdateNominationData['body'];
				patches.push(body);
				karaoke = { ...karaoke, isVotable: body.isVotable ?? karaoke.isVotable };
				return { status: 204 };
			}
		});
		await page.goto('/tools/voting');

		const karaokeSwitch = page.getByRole('switch', { name: 'Караоке' });
		await expect(page.getByRole('switch', { name: 'Косплей-соло' })).toBeChecked();
		await expect(karaokeSwitch).not.toBeChecked();

		await karaokeSwitch.click();

		await expect(karaokeSwitch).toBeChecked();
		await expect(karaokeSwitch).toBeEnabled();
		expect(patches).toEqual([{ isVotable: true }]);
	});

	test('a failed switch goes back and says why', async ({ page, api }) => {
		api.use({
			...organizer(),
			'GET /voting/dashboard': json(dashboard([SOLO])),
			[`PATCH /voting/nominations/${SOLO.id}`]: problem('NOMINATION_NOT_FOUND', 404)
		});
		await page.goto('/tools/voting');

		const soloSwitch = page.getByRole('switch', { name: 'Косплей-соло' });
		await soloSwitch.click();

		await expect(page.getByText('Не удалось изменить номинацию')).toBeVisible();
		await expect(soloSwitch).toBeChecked();
	});
});
