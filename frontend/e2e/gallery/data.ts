import type {
	GetQuestResponse,
	GetVotingNominationResponse,
	LeaderboardEntryResponse,
	NotificationResponse,
	ScheduleEntryResponse,
	SubscriptionFullResponse
} from '../../src/lib/api/generated/types.gen';
import type { ScheduleEventFullResponse } from '../../src/lib/types/schedule';

export const GALLERY_NOW = new Date('2027-03-13T15:00:00+03:00');

const MINUTE_MS = 60_000;

type Act = [title: string, block: string | null, nomination: string | null, duration: number];

const ACTS: Act[] = [
	['Торжественное открытие фестиваля', null, null, 900],
	['Хацунэ Мику — Vocaloid', 'Блок 1', 'Одиночное дефиле', 180],
	['Эдвард Элрик — Стальной алхимик', 'Блок 1', 'Одиночное дефиле', 180],
	['Сейлор Мун — Сейлор Мун', 'Блок 1', 'Одиночное дефиле', 180],
	['Тандзиро Камадо — Клинок, рассекающий демонов', 'Блок 1', 'Одиночное дефиле', 180],
	['Перерыв', 'Блок 1', null, 900],
	['Команда 7 — Наруто', 'Блок 2', 'Групповое дефиле', 300],
	['Отряд разведки — Атака титанов', 'Блок 2', 'Групповое дефиле', 300],
	['Класс 1-А — Моя геройская академия', 'Блок 2', 'Групповое дефиле', 300],
	['Караоке-баттл', 'Блок 3', 'Караоке', 1800],
	['Награждение и закрытие', 'Блок 3', null, 1200]
];

const CURRENT_NUMBER = 3;

const schedule: ScheduleEventFullResponse[] = ACTS.map(
	([title, , nomination, duration], index) => ({
		type: 'event',
		id: `event-${index + 1}`,
		number: index + 1,
		title,
		durationSeconds: duration,
		isSkipped: false,
		nominationTitle: nomination,
		position: index + 1
	})
);

export const currentEventId = `event-${CURRENT_NUMBER}`;

export const scheduleEntries: ScheduleEntryResponse[] = schedule.flatMap((event, index) => {
	const block = ACTS[index]?.[1] ?? null;
	const previousBlock = ACTS[index - 1]?.[1] ?? null;
	if (block === null || block === previousBlock) return [event];
	const blockStart: ScheduleEntryResponse = {
		type: 'block_start',
		id: `block-${index + 1}`,
		title: block
	};
	return [blockStart, event];
});

function subscription(number: number, leadMinutes: number): SubscriptionFullResponse {
	const event = schedule.find((row) => row.number === number);
	if (!event) throw new Error(`No act №${number} in the gallery schedule`);
	return {
		id: `subscription-${number}`,
		leadMinutes,
		event: {
			id: event.id,
			number: event.number,
			title: event.title,
			position: event.position
		}
	};
}

export const subscriptions: SubscriptionFullResponse[] = [subscription(5, 15), subscription(8, 30)];

const SINGLE_DEFILE_VOTES: readonly number[] = [8, 18, 23, 12];

export const singleDefile: GetVotingNominationResponse = {
	id: 'nomination-single',
	code: 'single',
	title: 'Одиночное дефиле',
	worksUrl: null,
	participantsCount: 4,
	userVote: { id: 'vote-1', participantId: 'participant-2' },
	participants: schedule.slice(1, 5).map((event, index) => ({
		id: `participant-${index + 1}`,
		title: event.title,
		votingNumber: index + 1,
		votesCount: SINGLE_DEFILE_VOTES[index] ?? 0,
		userVote: index === 1 ? { id: 'vote-1' } : null
	}))
};

function notification(
	minutesAgo: number,
	type: NotificationResponse['type'],
	title: string,
	body: string,
	overrides: Partial<NotificationResponse> = {}
): NotificationResponse {
	const createdAt = new Date(GALLERY_NOW.getTime() - minutesAgo * MINUTE_MS).toISOString();
	return {
		id: `notification-${minutesAgo}`,
		title,
		body,
		type,
		path: null,
		mailingId: null,
		createdAt,
		seenAt: createdAt,
		...overrides
	};
}

export const notifications: NotificationResponse[] = [
	notification(
		34,
		'schedule_subscription',
		'Уведомление о подписке',
		'До начала выступления <b>№005 «Тандзиро Камадо — Клинок, рассекающий демонов»</b> осталось <b>2 выступления</b>',
		{ path: '/schedule', seenAt: null }
	),
	notification(
		35,
		'schedule_change',
		'На сцене',
		'<b>Сейчас:</b> №003 <b>Эдвард Элрик — Стальной алхимик</b>\n<b>Затем:</b> №004 Сейлор Мун — Сейлор Мун',
		{ path: '/schedule', seenAt: null }
	),
	notification(
		60,
		'broadcast',
		'Рассылка от организаторов',
		'Голосование открыто! Выбирайте любимые костюмы до конца дня.'
	),
	notification(
		120,
		'broadcast',
		'Рассылка от организаторов',
		'Гардероб работает до 21:00. Не забудьте забрать вещи после закрытия.'
	)
];

const QUEST_RIVALS = [
	{ username: 'РыжийКот09', points: 185 },
	{ username: 'СонныйСамурай15', points: 160 },
	{ username: 'НочнойФилин88', points: 140 }
];
const QUEST_CHASERS = [
	{ username: 'НеоновыйПилот31', points: 95 },
	{ username: 'ОгненныйРамен21', points: 80 },
	{ username: 'ПушистыйХомяк77', points: 65 }
];

function questEntry(rank: number, username: string, points: number): LeaderboardEntryResponse {
	return {
		rank,
		player: {
			id: `01890000-0000-7000-8000-0000000004${String(rank).padStart(2, '0')}`,
			number: 615200 + rank,
			username,
			avatarSeed: `galleryQuest${String(rank).padStart(2, '0')}`,
			points
		}
	};
}

const ownQuestEntry: LeaderboardEntryResponse = {
	rank: 4,
	player: {
		id: '01890000-0000-7000-8000-000000000001',
		number: 482913,
		username: 'ПушистыйПингвин42',
		avatarSeed: 'e2eSeedVisitor',
		points: 120
	}
};

export const questStanding: GetQuestResponse = {
	points: 120,
	rank: 4,
	leaderboardEntries: [
		...QUEST_RIVALS.map((rival, index) => questEntry(index + 1, rival.username, rival.points)),
		ownQuestEntry,
		...QUEST_CHASERS.map((chaser, index) => questEntry(index + 5, chaser.username, chaser.points))
	],
	ownEntry: null
};
