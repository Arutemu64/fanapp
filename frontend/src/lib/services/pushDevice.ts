import * as Sentry from '@sentry/vue';
import { shallowRef } from 'vue';

import { getApiErrorCode } from '#lib/api/errors.js';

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

interface PushDeviceOptions {
	backend: PushBackend;
	vapidKey: () => string | null | undefined;
	browser?: PushBrowser;
}

export class PushDevice {
	state = shallowRef<PushDeviceState>('unknown');
	isBusy = shallowRef(true);

	readonly #backend: PushBackend;
	readonly #vapidKey: () => string | null | undefined;
	readonly #browser: PushBrowser;

	constructor({ backend, vapidKey, browser = browserPush }: PushDeviceOptions) {
		this.#backend = backend;
		this.#vapidKey = vapidKey;
		this.#browser = browser;
	}

	async refresh() {
		this.isBusy.value = true;
		try {
			const found = await inspectBrowser(this.#browser);
			if (typeof found === 'string') {
				this.state.value = found;
				return;
			}
			this.state.value = (await this.#backend.isRegistered(found.endpoint)) ? 'on' : 'off';
		} catch (error) {
			console.error('Error checking push subscription:', error);
			this.state.value = 'unknown';
		} finally {
			this.isBusy.value = false;
		}
	}

	toggle(): Promise<PushToggleOutcome> {
		return this.state.value === 'on' ? this.#disable() : this.#enable();
	}

	async #disable(): Promise<PushToggleOutcome> {
		this.isBusy.value = true;
		try {
			const subscription = await this.#browser.getSubscription();
			if (subscription) {
				await this.#backend.unregister(subscription.endpoint).catch((error: unknown) => {
					console.error('Failed to remove subscription from server:', error);
				});
				await subscription.unsubscribe();
			}
			this.state.value = 'off';
			return 'disabled';
		} catch (error) {
			console.error('Failed to unsubscribe', error);
			return 'disable-failed';
		} finally {
			this.isBusy.value = false;
		}
	}

	async #enable(): Promise<PushToggleOutcome> {
		if (this.state.value === 'unsupported' || !this.#browser.isSupported()) {
			return 'unsupported';
		}

		this.isBusy.value = true;
		let browserSubscribed = false;
		try {
			const key = this.#vapidKey();
			if (!key) {
				Sentry.captureMessage('Push subscribe blocked: missing VAPID key', {
					level: 'warning',
					tags: { push_outcome: 'no_vapid_key' }
				});
				return 'unavailable';
			}

			const refusal = await this.#ensurePermission();
			if (refusal) return refusal;

			const subscription = await this.#browser.subscribe(key);
			browserSubscribed = true;
			return await this.#register(subscription);
		} catch (error: unknown) {
			console.error('Failed to subscribe:', error);
			Sentry.captureException(error, {
				tags: { push_outcome: browserSubscribed ? 'backend_request_threw' : 'subscribe_threw' }
			});
			return 'failed';
		} finally {
			this.isBusy.value = false;
		}
	}

	async #ensurePermission(): Promise<PushToggleOutcome | null> {
		const current = this.#browser.permission();
		if (current === 'denied') {
			this.state.value = 'blocked';
			return 'blocked';
		}
		if (current !== 'default') return null;

		const permission = await this.#browser.requestPermission();
		if (permission === 'granted') return null;
		if (permission === 'denied') {
			this.state.value = 'blocked';
		}
		Sentry.addBreadcrumb({
			category: 'push',
			level: 'info',
			message: 'Push permission not granted',
			data: { permission }
		});
		return 'not-granted';
	}

	async #register(subscription: PushSubscription): Promise<PushToggleOutcome> {
		const { endpoint, keys } = subscription.toJSON();
		if (!endpoint || !keys?.p256dh || !keys.auth) {
			Sentry.captureMessage('Push subscribe returned an incomplete subscription', {
				level: 'warning',
				tags: { push_outcome: 'invalid_subscription' }
			});
			await this.#discard(subscription);
			return 'incomplete';
		}

		try {
			await this.#backend.register({ endpoint, p256dh: keys.p256dh, auth: keys.auth });
		} catch (error: unknown) {
			console.error('API Error:', error);
			Sentry.captureMessage('Push subscribe rejected by backend', {
				level: 'warning',
				tags: { push_outcome: 'backend_rejected' },
				extra: { code: getApiErrorCode(error) }
			});
			await this.#discard(subscription);
			return 'rejected';
		}

		this.state.value = 'on';
		return 'enabled';
	}

	async #discard(subscription: PushSubscription) {
		try {
			await subscription.unsubscribe();
		} catch (error) {
			console.error('Failed to roll back push subscription:', error);
		}
	}
}
