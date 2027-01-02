import * as Sentry from '@sentry/vue';
import { type MaybeRefOrGetter, readonly, type Ref, shallowRef, toValue } from 'vue';

import { getApiErrorCode } from '#lib/api/errors.js';
import {
	checkPushSubscription,
	createPushSubscription,
	deletePushSubscription
} from '#lib/api/generated/index.js';

import { trackEvent } from './analytics.js';
import { browserPush, type PushBrowser } from './pushBrowser.js';

export type PushDeviceState = 'on' | 'off' | 'unknown' | 'blocked' | 'unsupported';

export type DevicePushState = 'on' | 'off' | 'unknown';

export type PushToggleOutcome =
	| 'enabled'
	| 'disabled'
	| 'unsupported'
	| 'unavailable'
	| 'blocked'
	| 'not-granted'
	| 'incomplete'
	| 'rejected'
	| 'failed'
	| 'disable-failed';

interface PushRegistration {
	endpoint: string;
	p256dh: string;
	auth: string;
}

export interface PushBackend {
	isRegistered: (endpoint: string) => Promise<boolean>;
	register: (registration: PushRegistration) => Promise<void>;
	unregister: (endpoint: string) => Promise<void>;
}

export function createApiPushBackend(isCurrentOwner: () => boolean): PushBackend {
	return {
		async isRegistered(endpoint) {
			const { data } = await checkPushSubscription({ body: { endpoint }, throwOnError: true });
			return data.subscribed;
		},
		async register(body) {
			if (!isCurrentOwner()) throw new Error('Account changed');
			await createPushSubscription({ body, throwOnError: true });
			trackEvent('push-enable');
		},
		async unregister(endpoint) {
			await deletePushSubscription({ body: { endpoint }, throwOnError: true });
			trackEvent('push-disable');
		}
	};
}

async function inspectBrowser(
	browser: PushBrowser
): Promise<PushSubscription | 'unsupported' | 'blocked' | 'off'> {
	if (!browser.isSupported()) {
		return 'unsupported';
	}
	if (browser.permission() === 'denied') {
		return 'blocked';
	}
	return (await browser.getSubscription()) ?? 'off';
}

export async function getDevicePushState(
	browser: PushBrowser = browserPush
): Promise<DevicePushState> {
	try {
		const found = await inspectBrowser(browser);
		if (typeof found === 'string') {
			return 'off';
		}
		return 'on';
	} catch {
		return 'unknown';
	}
}

export async function pushShowsOverOpenApp(browser: PushBrowser = browserPush): Promise<boolean> {
	if (!browser.isSupported() || !browser.showsPushItself()) {
		return false;
	}
	return (await getDevicePushState(browser)) === 'on';
}

export async function unsubscribeDevicePush(browser: PushBrowser = browserPush): Promise<void> {
	if (!browser.isSupported()) {
		return;
	}
	try {
		const subscription = await browser.getSubscription();
		await subscription?.unsubscribe();
	} catch (error) {
		Sentry.captureException(error, { tags: { source: 'push-unsubscribe' } });
	}
}

async function discardSubscription(subscription: PushSubscription) {
	try {
		await subscription.unsubscribe();
	} catch (error) {
		console.error('Failed to roll back push subscription:', error);
	}
}

async function ensurePermission(
	browser: PushBrowser,
	state: Ref<PushDeviceState>
): Promise<PushToggleOutcome | null> {
	const current = browser.permission();
	if (current === 'denied') {
		state.value = 'blocked';
		return 'blocked';
	}
	if (current !== 'default') return null;

	const permission = await browser.requestPermission();
	if (permission === 'granted') return null;
	if (permission === 'denied') {
		state.value = 'blocked';
	}
	Sentry.addBreadcrumb({
		category: 'push',
		level: 'info',
		message: 'Push permission not granted',
		data: { permission }
	});
	return 'not-granted';
}

async function registerSubscription(
	backend: PushBackend,
	subscription: PushSubscription,
	state: Ref<PushDeviceState>
): Promise<PushToggleOutcome> {
	const { endpoint, keys } = subscription.toJSON();
	if (!endpoint || !keys?.p256dh || !keys.auth) {
		Sentry.captureMessage('Push subscribe returned an incomplete subscription', {
			level: 'warning',
			tags: { push_outcome: 'invalid_subscription' }
		});
		await discardSubscription(subscription);
		return 'incomplete';
	}

	try {
		await backend.register({ endpoint, p256dh: keys.p256dh, auth: keys.auth });
	} catch (error: unknown) {
		console.error('API Error:', error);
		Sentry.captureMessage('Push subscribe rejected by backend', {
			level: 'warning',
			tags: { push_outcome: 'backend_rejected' },
			extra: { code: getApiErrorCode(error) }
		});
		await discardSubscription(subscription);
		return 'rejected';
	}

	state.value = 'on';
	return 'enabled';
}

async function disablePush(
	browser: PushBrowser,
	backend: PushBackend,
	state: Ref<PushDeviceState>
): Promise<PushToggleOutcome> {
	try {
		const subscription = await browser.getSubscription();
		if (subscription) {
			await backend.unregister(subscription.endpoint).catch((error: unknown) => {
				console.error('Failed to remove subscription from server:', error);
			});
			await subscription.unsubscribe();
		}
		state.value = 'off';
		return 'disabled';
	} catch (error) {
		console.error('Failed to unsubscribe', error);
		return 'disable-failed';
	}
}

async function enablePush(
	browser: PushBrowser,
	backend: PushBackend,
	vapidKey: string | null | undefined,
	state: Ref<PushDeviceState>
): Promise<PushToggleOutcome> {
	let browserSubscribed = false;
	try {
		if (!vapidKey) {
			Sentry.captureMessage('Push subscribe blocked: missing VAPID key', {
				level: 'warning',
				tags: { push_outcome: 'no_vapid_key' }
			});
			return 'unavailable';
		}

		const refusal = await ensurePermission(browser, state);
		if (refusal) return refusal;

		const subscription = await browser.subscribe(vapidKey);
		browserSubscribed = true;
		return await registerSubscription(backend, subscription, state);
	} catch (error: unknown) {
		console.error('Failed to subscribe:', error);
		Sentry.captureException(error, {
			tags: { push_outcome: browserSubscribed ? 'backend_request_threw' : 'subscribe_threw' }
		});
		return 'failed';
	}
}

export interface UsePushDeviceOptions {
	backend: PushBackend;
	vapidKey: MaybeRefOrGetter<string | null | undefined>;
	browser?: PushBrowser;
}

export function usePushDevice({ backend, vapidKey, browser = browserPush }: UsePushDeviceOptions) {
	const state = shallowRef<PushDeviceState>('unknown');
	const isBusy = shallowRef(true);

	async function refresh() {
		isBusy.value = true;
		try {
			const found = await inspectBrowser(browser);
			if (typeof found === 'string') {
				state.value = found;
				return;
			}
			state.value = (await backend.isRegistered(found.endpoint)) ? 'on' : 'off';
		} catch (error) {
			console.error('Error checking push subscription:', error);
			state.value = 'unknown';
		} finally {
			isBusy.value = false;
		}
	}

	async function toggle(): Promise<PushToggleOutcome> {
		if (state.value !== 'on' && (state.value === 'unsupported' || !browser.isSupported())) {
			return 'unsupported';
		}
		isBusy.value = true;
		try {
			return state.value === 'on'
				? await disablePush(browser, backend, state)
				: await enablePush(browser, backend, toValue(vapidKey), state);
		} finally {
			isBusy.value = false;
		}
	}

	return {
		state: readonly(state),
		isBusy: readonly(isBusy),
		refresh,
		toggle
	};
}
