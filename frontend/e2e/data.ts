import type { CurrentUserResponse, PublicConfigResponse } from '../src/lib/api/generated/index.js';
export const config: PublicConfigResponse = {
	festivalStartsAt: '2027-04-01T04:00:00Z',
	festivalEndsAt: '2027-04-01T14:00:00Z',
	questEnabled: false,
	questMaxAward: 100,
	scheduleChangeoverSeconds: 30,
	deployment: {
		timezone: 'Asia/Yekaterinburg',
		socialProviders: [],
		notifications: {
			vapidPublicKey: null,
			telegramEnabled: false,
			telegramBotUsername: null,
			vkEnabled: false,
			vkGroupId: null
		}
	}
};
export const visitor: CurrentUserResponse = {
	id: '11111111-1111-4111-8111-111111111111',
	username: 'Anya',
	avatarSeed: 'sample',
	role: 'visitor',
	number: 1,
	permissions: [],
	email: 'anya@example.com',
	socialIdentities: [],
	ticket: null,
	settings: {
		receiveAllAnnouncements: true,
		receiveTelegramNotifications: false,
		receiveVkNotifications: false
	},
	hasPassword: true,
	canRecoverPassword: false,
	recentlyAuthenticated: true
};
