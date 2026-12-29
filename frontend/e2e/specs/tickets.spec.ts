import type {
	ListSyncSourcesResponse,
	ListTicketsResponse,
	SetTCloudEventRolesRequest,
	SyncRunResponse,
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
	{ source: 'cosplay2', available: true, lastRun: null, recentRuns: [], lastSuccessAt: null },
	{ source: 'tcloud', available: true, lastRun: null, recentRuns: [], lastSuccessAt: null }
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

test('retries a failed sync and refreshes the result without a live event', async ({
	page,
	expectAccessible,
	api
}) => {
	api.use(organizer());
	const failed: SyncRunResponse = {
		source: 'cosplay2',
		id: HOLDER_ID,
		trigger: 'scheduled',
		status: 'failed',
		createdAt: '2026-12-27T13:00:00Z',
		startedAt: '2026-12-27T13:00:05Z',
		finishedAt: '2026-12-27T13:00:07Z',
		result: null,
		error: 'Проверь номинации в Cosplay2.',
		newTickets: null,
		revokedTickets: null
	};
	let latest = failed;
	api.use({
		'GET /sync/sources': () =>
			json<ListSyncSourcesResponse>({
				sources: [
					{
						source: 'cosplay2',
						available: true,
						lastRun: latest,
						lastSuccessAt: latest.status === 'finished' ? latest.finishedAt : null,
						recentRuns: latest === failed ? [failed] : [latest, failed]
					}
				]
			}),
		'POST /sync/cosplay2': (route) => {
			const id = new URL(route.request().url()).searchParams.get('requestId') ?? '';
			latest = {
				...failed,
				id,
				trigger: 'manual',
				status: 'pending',
				createdAt: '2026-12-27T13:02:00Z',
				startedAt: null,
				finishedAt: null,
				error: null
			};
			api.use({
				[`GET /sync/runs/${id}`]: () => {
					latest = {
						...latest,
						status: 'finished',
						startedAt: '2026-12-27T13:02:01Z',
						finishedAt: '2026-12-27T13:02:05Z',
						result: 'Номинаций: 2, участников: 38'
					};
					return json(latest);
				}
			});
			return json(latest, 202);
		}
	});
	await page.goto('/tools/sync');
	await expect(page.getByText('Проверь номинации в Cosplay2.')).toBeVisible();
	await page.getByRole('button', { name: 'Повторить синхронизацию' }).click();
	await expect(page.getByText('Номинаций: 2, участников: 38')).toBeVisible();
	expect(latest.id).toMatch(/^[a-f0-9-]{36}$/u);
	expect(api.countCalls('POST /sync/cosplay2')).toBe(1);
	await page.getByText('Предыдущие запуски').click();
	await expect(page.getByText(/По расписанию/u)).toBeVisible();
	await expect(page.getByText('Проверь номинации в Cosplay2.')).toBeVisible();
	await expectAccessible();
	expect(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(
		true
	);
});

test('shows elapsed time as soon as a queued sync starts running', async ({ page, api }) => {
	const now = Date.now();
	const pending: SyncRunResponse = {
		source: 'cosplay2',
		id: HOLDER_ID,
		trigger: 'scheduled',
		status: 'pending',
		createdAt: new Date(now).toISOString(),
		startedAt: null,
		finishedAt: null,
		result: null,
		error: null,
		newTickets: null,
		revokedTickets: null
	};
	const running = Promise.withResolvers<SyncRunResponse>();
	api.use({
		...organizer(),
		'GET /sync/sources': json<ListSyncSourcesResponse>({
			sources: [
				{
					source: pending.source,
					available: true,
					lastSuccessAt: null,
					lastRun: pending,
					recentRuns: [pending]
				}
			]
		}),
		[`GET /sync/runs/${pending.id}`]: async () => json(await running.promise)
	});

	await page.clock.install({ time: now });
	await page.goto('/tools/sync');
	await expect(page.getByText(/В очереди с/u)).toBeVisible();
	await page.clock.pauseAt(now + 10_000);
	running.resolve({
		...pending,
		status: 'running',
		startedAt: new Date(now + 5_000).toISOString()
	});
	// Let the query publish its response without reaching the clock's first tick.
	await expect
		.poll(async () => {
			await page.clock.runFor(10);
			return page.getByText('Выполняется', { exact: true }).isVisible();
		})
		.toBe(true);
	await expect(page.getByText('Время работы — 5 секунд')).toBeVisible();
	await page.clock.runFor(1000);
	await expect(page.getByText('Время работы — 6 секунд')).toBeVisible();
});
