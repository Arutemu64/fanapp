import { describe, expect, it } from 'vitest';

import type { CurrentUserResponse } from '#lib/api/generated/index.js';

import { getNotificationsOn, getReadySteps, type ReadyStepsInput } from './readySteps';

const DONE: ReadyStepsInput = {
	signedIn: true,
	hasTicket: true,
	votingEnded: false,
	ticketAskedElsewhere: false,
	hasProgramme: true,
	hasSubscriptions: true,
	notificationsOn: true,
	install: 'installed',
	installBeforeNotifications: false
};

describe('getReadySteps', () => {
	it('offers a guest only sign-in, plus install where it is available', () => {
		const guest = { ...DONE, signedIn: false, hasTicket: false };

		expect(getReadySteps({ ...guest, install: 'unavailable' })).toEqual(['account']);
		expect(getReadySteps({ ...guest, install: 'available' })).toEqual(['account', 'install']);
	});

	it('runs empty once everything is done', () => {
		expect(getReadySteps(DONE)).toEqual([]);
	});

	it('lists open steps for a new account in priority order', () => {
		const steps = getReadySteps({
			...DONE,
			hasTicket: false,
			hasSubscriptions: false,
			notificationsOn: false,
			install: 'available'
		});

		expect(steps).toEqual(['ticket', 'subscribe', 'notifications', 'install']);
	});

	it('puts install before notifications where push needs an installed app', () => {
		const steps = getReadySteps({
			...DONE,
			notificationsOn: false,
			install: 'available',
			installBeforeNotifications: true
		});

		expect(steps).toEqual(['install', 'notifications']);
	});

	it('drops the ticket step once voting has ended or the voting card asks for it', () => {
		expect(getReadySteps({ ...DONE, hasTicket: false, votingEnded: true })).toEqual([]);
		expect(getReadySteps({ ...DONE, hasTicket: false, ticketAskedElsewhere: true })).toEqual([]);
	});

	it('skips subscribing until a programme is published', () => {
		expect(getReadySteps({ ...DONE, hasProgramme: false, hasSubscriptions: false })).toEqual([]);
	});

	it('hides the notifications step while the device check is pending', () => {
		expect(getReadySteps({ ...DONE, notificationsOn: null })).toEqual([]);
	});

	it('hides install where the browser cannot install', () => {
		expect(getReadySteps({ ...DONE, install: 'unavailable' })).toEqual([]);
	});
});

function member(overrides: Partial<CurrentUserResponse> = {}): CurrentUserResponse {
	return {
		id: 'u',
		number: 100000,
		username: 'visitor',
		role: 'visitor',
		email: null,
		avatarSeed: 'testSeed',
		hasPassword: true,
		canRecoverPassword: false,
		recentlyAuthenticated: true,
		ticket: null,
		permissions: [],
		settings: {
			receiveAllAnnouncements: true,
			receiveTelegramNotifications: true,
			receiveVkNotifications: true
		},
		socialIdentities: [],
		...overrides
	};
}

const channels = { telegramEnabled: true, vkEnabled: true, vapidPublicKey: 'key' };

describe('getNotificationsOn', () => {
	it('skips the reminder when the server offers no notification channels', () => {
		expect(
			getNotificationsOn(member(), 'off', {
				telegramEnabled: false,
				vkEnabled: false,
				vapidPublicKey: null
			})
		).toBeNull();
	});

	it('follows the device push state when no messenger is linked', () => {
		expect(getNotificationsOn(member(), 'on', channels)).toBe(true);
		expect(getNotificationsOn(member(), 'off', channels)).toBe(false);
		expect(getNotificationsOn(member(), 'unknown', channels)).toBeNull();
	});

	it('counts a linked messenger with notifications on, whatever the device says', () => {
		const telegram = member({
			socialIdentities: [{ provider: 'telegram', canUnlink: false }]
		});

		expect(getNotificationsOn(telegram, 'off', channels)).toBe(true);
	});

	it('ignores a linked messenger whose notifications are off', () => {
		const vkMuted = member({
			socialIdentities: [{ provider: 'vk', canUnlink: false }],
			settings: {
				receiveAllAnnouncements: true,
				receiveTelegramNotifications: true,
				receiveVkNotifications: false
			}
		});

		expect(getNotificationsOn(vkMuted, 'off', channels)).toBe(false);
	});
});
