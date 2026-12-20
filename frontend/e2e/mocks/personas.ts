import type {
	CurrentUserResponse,
	UserSettingsResponse
} from '../../src/lib/api/generated/types.gen';
import type { Handlers } from './api';

import { json } from './api';

type User = CurrentUserResponse;

const DEFAULT_SETTINGS: UserSettingsResponse = {
	receiveAllAnnouncements: true,
	receiveTelegramNotifications: true,
	receiveVkNotifications: true
};

function user(overrides: Partial<User> = {}): User {
	return {
		id: '01890000-0000-7000-8000-000000000001',
		number: 482913,
		username: 'ЛунныйЛис07',
		role: 'visitor',
		email: null,
		avatarSeed: 'e2eSeedVisitor',
		hasPassword: false,
		canRecoverPassword: false,
		recentlyAuthenticated: true,
		ticket: null,
		permissions: [],
		settings: DEFAULT_SETTINGS,
		socialIdentities: [],
		...overrides
	};
}

export function loggedInAs(overrides: Partial<User> = {}): Handlers {
	return { 'GET /me': json<User>(user(overrides)) };
}

export function organizer(overrides: Partial<User> = {}): Handlers {
	return loggedInAs({
		role: 'organizer',
		username: 'ВажныйФилин01',
		permissions: ['*'],
		...overrides
	});
}
