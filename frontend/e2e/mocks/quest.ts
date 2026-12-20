import type {
	GetQuestResponse,
	ListQuestAwardsResponse,
	ListQuestHistoryResponse,
	PublicConfigResponse,
	QuestPlayerResponse
} from '../../src/lib/api/generated/types.gen';
import type { Handlers } from './api';

import { json } from './api';
import { deployment } from './defaults';

const NAMES = [
	'РыжийКот09',
	'СонныйСамурай15',
	'НочнойФилин88',
	'НеоновыйПилот31',
	'МятныйПончик50',
	'ОгненныйРамен21',
	'ПушистыйХомяк77',
	'ДобрыйДракон36',
	'ШустрыйНиндзя03',
	'ЗолотойГрифон58'
];

export function questPlayer(index: number, points: number): QuestPlayerResponse {
	return {
		id: `01890000-0000-7000-8000-0000000001${String(index).padStart(2, '0')}`,
		number: 731400 + index,
		username: NAMES[index] ?? `player_${index}`,
		avatarSeed: `questSeed${index}`,
		points
	};
}

export const QUEST: GetQuestResponse = {
	points: 35,
	rank: 23,
	leaderboardEntries: NAMES.map((_, index) => ({
		rank: index + 1,
		player: questPlayer(index, 240 - index * 15)
	})),
	ownEntry: {
		rank: 23,
		player: {
			id: '01890000-0000-7000-8000-000000000001',
			number: 482913,
			username: 'ЛунныйЛис07',
			avatarSeed: 'e2eSeedVisitor',
			points: 35
		}
	}
};

const minutesAgo = (minutes: number) => new Date(Date.now() - minutes * 60_000).toISOString();

export const QUEST_HISTORY: ListQuestHistoryResponse = {
	nextCursor: null,
	awards: [
		{
			id: '01890000-0000-7000-8000-000000000401',
			amount: 15,
			message: 'Косплей-фотозона',
			createdAt: minutesAgo(5),
			cancelledAt: null
		},
		{
			id: '01890000-0000-7000-8000-000000000402',
			amount: 20,
			message: 'Викторина на главной сцене',
			createdAt: minutesAgo(40),
			cancelledAt: null
		},
		{
			id: '01890000-0000-7000-8000-000000000403',
			amount: 10,
			message: 'Ошибочное начисление',
			createdAt: minutesAgo(50),
			cancelledAt: minutesAgo(45)
		}
	]
};

export const QUEST_AWARDS: ListQuestAwardsResponse = {
	nextCursor: null,
	awards: [
		{
			id: '01890000-0000-7000-8000-000000000301',
			amount: 20,
			message: 'Нашла все пасхалки на карте',
			createdAt: minutesAgo(2),
			cancelledAt: null,
			user: { id: questPlayer(0, 0).id, username: 'РыжийКот09' },
			awardedBy: { id: '01890000-0000-7000-8000-000000000002', username: 'ЛовкийСтраж12' },
			canCancel: true
		},
		{
			id: '01890000-0000-7000-8000-000000000302',
			amount: 10,
			message: 'Викторина по Гибли',
			createdAt: minutesAgo(40),
			cancelledAt: null,
			user: { id: questPlayer(2, 0).id, username: 'НочнойФилин88' },
			awardedBy: { id: '01890000-0000-7000-8000-000000000002', username: 'ЛовкийСтраж12' },
			canCancel: false
		},
		{
			id: '01890000-0000-7000-8000-000000000303',
			amount: 50,
			message: 'Косплей-челлендж',
			createdAt: minutesAgo(55),
			cancelledAt: minutesAgo(50),
			user: { id: questPlayer(5, 0).id, username: 'ОгненныйРамен21' },
			awardedBy: { id: '01890000-0000-7000-8000-000000000002', username: 'ЛовкийСтраж12' },
			canCancel: false
		}
	]
};

export function questConfig(): Handlers {
	const now = Date.now();
	const day = 24 * 60 * 60 * 1000;
	return {
		'GET /config': json<PublicConfigResponse>({
			deployment,
			festivalStartsAt: new Date(now - day).toISOString(),
			festivalEndsAt: new Date(now + day).toISOString(),
			questEnabled: true,
			questMaxAward: 100,
			scheduleChangeoverSeconds: 30
		}),
		'GET /quest': json(QUEST),
		'GET /quest/history': json(QUEST_HISTORY)
	};
}
