import { clientsClaim, setCacheNameDetails } from 'workbox-core';
import { ExpirationPlugin } from 'workbox-expiration';
import { createHandlerBoundToURL, precacheAndRoute, type PrecacheEntry } from 'workbox-precaching';
import { NavigationRoute, registerRoute } from 'workbox-routing';
import { CacheFirst } from 'workbox-strategies';

import { m } from '../src/lib/paraglide/messages.js';
import { openNotification } from './notificationClick';

declare const self: ServiceWorkerGlobalScope & { __WB_MANIFEST: PrecacheEntry[] };
setCacheNameDetails({ prefix: 'fanfan-vue' });
precacheAndRoute(self.__WB_MANIFEST);
registerRoute(
	new NavigationRoute(createHandlerBoundToURL('/200.html'), { denylist: [/^\/api(?:\/|\?|$)/i] })
);
registerRoute(
	({ url, request, sameOrigin }) =>
		sameOrigin &&
		request.destination === 'image' &&
		/^\/_app\/immutable\/.*\.(?:png|avif|webp|jpe?g)$/.test(url.pathname),
	new CacheFirst({
		cacheName: 'fanfan-vue-images',
		plugins: [
			new ExpirationPlugin({
				maxEntries: 60,
				maxAgeSeconds: 30 * 24 * 60 * 60,
				purgeOnQuotaError: true
			})
		]
	})
);
clientsClaim();
interface DeclarativePushMessage {
	notification: {
		title: string;
		body: string;
		navigate: string;
		tag?: string;
		renotify?: boolean;
		data?: {
			test?: boolean;
		};
	};
}

interface DeclarativePushEvent extends PushEvent {
	readonly notification?: Notification | null;
}

interface NotificationClickData {
	url?: string;
}

async function hasVisibleAppClient() {
	const windowClients = await self.clients.matchAll({
		type: 'window',
		includeUncontrolled: true
	});

	return windowClients.some((client) => client.visibilityState === 'visible');
}

self.addEventListener('message', (event) => {
	if (event.data === 'skipWaiting') {
		void self.skipWaiting();
	}
});

function readPushMessage(data: PushMessageData | null): DeclarativePushMessage['notification'] {
	const fallback = { title: m.app_name(), body: m.push_default_body(), navigate: '/' };
	if (!data) {
		return fallback;
	}
	try {
		const message = data.json() as Partial<DeclarativePushMessage>;
		return { ...fallback, ...message.notification };
	} catch {
		return { ...fallback, body: data.text() };
	}
}

async function flagAppBadge() {
	if ('setAppBadge' in self.navigator) {
		await self.navigator.setAppBadge().catch(() => undefined);
	}
}

self.addEventListener('push', (event: DeclarativePushEvent) => {
	if (event.notification) {
		event.waitUntil(flagAppBadge());
		return;
	}

	const notification = readPushMessage(event.data);
	const options = {
		body: notification.body,
		icon: '/icons/icon-192.png',
		badge: '/icons/badge-96.png',
		tag: notification.tag,
		renotify: notification.renotify ?? false,
		data: {
			url: notification.navigate
		}
	};

	event.waitUntil(
		(async () => {
			if (!notification.data?.test && (await hasVisibleAppClient())) {
				return;
			}

			await flagAppBadge();
			await self.registration.showNotification(notification.title, options);
		})()
	);
});

self.addEventListener('notificationclick', (event: NotificationEvent) => {
	event.notification.close();

	const notificationData = (event.notification.data ?? {}) as NotificationClickData;
	event.waitUntil(
		self.clients
			.matchAll({ type: 'window', includeUncontrolled: true })
			.then((windows) =>
				openNotification(notificationData.url, self.location.origin, windows, (url) =>
					self.clients.openWindow(url)
				)
			)
	);
});
