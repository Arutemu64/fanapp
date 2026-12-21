import type {
	CaptchaChallengeResponse,
	GetVotingStatusResponse,
	HealthCheckResponse,
	ListUserNotificationsResponse,
	PublicConfigResponse,
	PublicDeploymentResponse,
	ScheduleResponse,
	UnreadNotificationsCountResponse
} from '../../src/lib/api/generated/types.gen';
import type { Handlers } from './api';

import { json, problem } from './api';

const DAY_MS = 86_400_000;
const now = Date.now();

export const deployment: PublicDeploymentResponse = {
	socialProviders: [],
	timezone: 'Europe/Moscow',
	notifications: {
		vapidPublicKey: null,
		vkEnabled: true,
		vkGroupId: 42,
		telegramEnabled: true,
		telegramBotUsername: 'festival_bot'
	}
};

export const publicConfig: PublicConfigResponse = {
	festivalStartsAt: new Date(now + DAY_MS).toISOString(),
	festivalEndsAt: new Date(now + 3 * DAY_MS).toISOString(),
	questEnabled: false,
	questMaxAward: 100,
	scheduleChangeoverSeconds: 30,
	deployment
};

export const baselineHandlers: Handlers = {
	'GET /debug/health': json<HealthCheckResponse>({ status: 'healthy' }),
	'GET /config': json(publicConfig),
	'GET /me': problem('USER_NOT_AUTHENTICATED', 401),
	'GET /schedule': json<ScheduleResponse>({ currentEventId: null, entries: [] }),
	'GET /schedule/subscriptions': json({ subscriptions: [] }),
	'GET /voting/status': json<GetVotingStatusResponse>({
		canVote: false,
		status: 'not_authenticated',
		votingStartsAt: null,
		votingEndsAt: null
	}),
	'GET /notifications': json<ListUserNotificationsResponse>({
		nextCursor: null,
		notifications: []
	}),
	'GET /notifications/unread-count': json<UnreadNotificationsCountResponse>({
		count: 0
	}),
	'GET /auth/captcha-challenge': json<CaptchaChallengeResponse>({ challenge: null })
};
