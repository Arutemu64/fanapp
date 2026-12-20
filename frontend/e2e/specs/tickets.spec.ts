import type {
	ListSyncSourcesResponse,
	ListTicketsResponse,
	SetTCloudEventRolesRequest,
	SyncSourceStatusResponse,
	TCloudEventRolesResponse
} from '../../src/lib/api/generated/types.gen';

import { expect, json, organizer, test } from '../fixtures';

const HOLDER_ID = '01890000-0000-7000-8000-0000000000c1';

const TICKETS: ListTicketsResponse = {
	total: 2,
	nextCursor: null,
	tickets: [
		{
			id: '01890000-0000-7000-8000-0000000000d1',
			barcode: 'FAN-ABCD-1234',
			role: 'participant',
			usedBy: { id: HOLDER_ID, username: 'ЛунныйКот42' },
			fromTicketscloud: false,
			revokedAt: null,
			createdAt: new Date().toISOString()
		},
		{
			id: '01890000-0000-7000-8000-0000000000d2',
			barcode: '7700112233',
			role: 'visitor',
			usedBy: null,
			fromTicketscloud: true,
			revokedAt: new Date().toISOString(),
			createdAt: new Date().toISOString()
		}
	]
};

const SOURCES: SyncSourceStatusResponse[] = [
	{ source: 'cosplay2', available: true, lastRun: null },
	{ source: 'tcloud', available: true, lastRun: null }
];

test.describe('tickets tool', () => {
	test('lists tickets with the user who linked each', async ({ page, api }) => {
		api.use(organizer());
		api.use({
			'GET /tickets': json<ListTicketsResponse>(TICKETS),
			'GET /tickets/tcloud-event-roles': json<TCloudEventRolesResponse>({
				available: true,
				eventRoles: []
			}),
			'GET /sync/sources': json<ListSyncSourcesResponse>({ sources: SOURCES })
		});

		await page.goto('/tools/tickets');

		await expect(page.getByText('2 билета')).toBeVisible();
		await expect(page.getByText('FAN-ABCD-1234')).toBeVisible();
		await expect(page.getByRole('link', { name: 'ЛунныйКот42' })).toHaveAttribute(
			'href',
			`/tools/users/${HOLDER_ID}`
		);
		await expect(page.getByText('Возврат', { exact: true })).toBeVisible();
	});

	test('saves the TicketsCloud event roles', async ({ page, api }) => {
		let saved: SetTCloudEventRolesRequest | null = null;
		api.use(organizer());
		api.use({
			'GET /tickets': json<ListTicketsResponse>({ total: 0, nextCursor: null, tickets: [] }),
			'GET /tickets/tcloud-event-roles': json<TCloudEventRolesResponse>({
				available: true,
				eventRoles: [{ eventId: 'event-volunteers', role: 'volunteer' }]
			}),
			'GET /sync/sources': json<ListSyncSourcesResponse>({ sources: SOURCES }),
			'PUT /tickets/tcloud-event-roles': (route) => {
				saved = route.request().postDataJSON() as SetTCloudEventRolesRequest;
				return { status: 204 };
			}
		});

		await page.goto('/tools/tickets');
		await page.getByRole('tab', { name: 'TicketsCloud' }).click();

		await expect(page.getByRole('heading', { name: 'TicketsCloud' })).toBeVisible();

		await page.getByRole('button', { name: 'Добавить мероприятие' }).click();
		await page.getByRole('textbox', { name: 'ID мероприятия 2' }).fill('event-cosplay');
		await page.getByRole('button', { name: 'Сохранить' }).click();

		await expect(page.getByText('Роли сохранены')).toBeVisible();
		expect(saved).toEqual({
			eventRoles: [
				{ eventId: 'event-volunteers', role: 'volunteer' },
				{ eventId: 'event-cosplay', role: 'participant' }
			]
		});
	});
});
