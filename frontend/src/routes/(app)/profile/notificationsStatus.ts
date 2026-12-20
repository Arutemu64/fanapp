import type { CurrentUserResponse } from '#lib/api/generated/index.js';
import type { DevicePushState } from '#lib/services/pushDevice.svelte.js';

import { m } from '#lib/paraglide/messages.js';
import { hasMessengerNotifications, type NotificationChannels } from '#lib/utils/users.js';

type ChannelOwner = Pick<CurrentUserResponse, 'settings' | 'socialIdentities'>;

export function notificationsStatus(
	devicePush: DevicePushState,
	user: ChannelOwner,
	channels: NotificationChannels | undefined
): string | undefined {
	if (devicePush === 'on' || hasMessengerNotifications(user, channels)) {
		return m.notifications_status_on();
	}
	if (devicePush === 'unknown') {
		return undefined;
	}
	return m.notifications_status_off();
}
