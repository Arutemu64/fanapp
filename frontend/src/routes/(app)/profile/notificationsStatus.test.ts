import { describe, expect, it } from 'vitest';

import type { SocialProvider } from '#lib/api/generated/index.js';

import { notificationsStatus } from './notificationsStatus';

function user(
	providers: SocialProvider[],
	settings: { receiveVkNotifications?: boolean; receiveTelegramNotifications?: boolean } = {}
) {
	return {
		socialIdentities: providers.map((provider) => ({ provider, canUnlink: false })),
		settings: {
			receiveAllAnnouncements: true,
			receiveVkNotifications: true,
			receiveTelegramNotifications: true,
			...settings
		}
	} as Parameters<typeof notificationsStatus>[1];
}

const channels = { telegramEnabled: true, vkEnabled: true, vapidPublicKey: 'key' };

describe('notificationsStatus', () => {
	it('ignores a linked messenger disabled on the server', () => {
		expect(notificationsStatus('off', user(['vk']), { ...channels, vkEnabled: false })).toBe(
			'Выключены'
		);
	});

	it('is on with push on this device', () => {
		expect(notificationsStatus('on', user([]), channels)).toBe('Включены');
	});

	it('is on through linked VK with its setting on, even with push off', () => {
		expect(notificationsStatus('off', user(['vk']), channels)).toBe('Включены');
	});

	it('is on through linked Telegram with its setting on', () => {
		expect(notificationsStatus('off', user(['telegram']), channels)).toBe('Включены');
	});

	it('is off when a linked channel has its setting off', () => {
		expect(
			notificationsStatus('off', user(['vk'], { receiveVkNotifications: false }), channels)
		).toBe('Выключены');
	});

	it('ignores a setting that is on for an unlinked account', () => {
		expect(notificationsStatus('off', user([]), channels)).toBe('Выключены');
	});

	it('says nothing when push is unknown and no other channel is on', () => {
		expect(notificationsStatus('unknown', user([]), channels)).toBeUndefined();
	});

	it('is still on through VK when push is unknown', () => {
		expect(notificationsStatus('unknown', user(['vk']), channels)).toBe('Включены');
	});
});
