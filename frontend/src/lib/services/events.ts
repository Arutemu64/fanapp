import { useQueryClient } from '@tanstack/vue-query';
import {
	useDocumentVisibility,
	useEventListener,
	useEventSource,
	useTimeoutFn,
	whenever
} from '@vueuse/core';
import { storeToRefs } from 'pinia';
import { shallowRef, watch } from 'vue';
import { useRoute } from 'vue-router';
import { toast } from 'vue-sonner';

import type { NotificationResponse } from '#lib/api/generated/index.js';

import {
	countUnreadNotificationsQueryKey,
	getPublicConfigQueryKey,
	getQuestQueryKey,
	getScheduleQueryKey,
	getVotingStatusQueryKey,
	listQuestHistoryQueryKey,
	listScheduleChangesQueryKey,
	listSyncSourcesQueryKey,
	listUserNotificationsQueryKey
} from '#lib/api/generated/@tanstack/vue-query.gen.js';
import { m } from '#lib/paraglide/messages.js';
import { useSessionStore } from '#lib/stores/session.js';

import {
	ALL_SSE_EVENTS,
	INVALID_PAYLOAD,
	readEventPayload,
	type SSEEventName,
	type SSEPayload
} from './eventsPayloads';
import { pushShowsOverOpenApp } from './pushDevice';

function affectedQueries(name: SSEEventName, payload: SSEPayload) {
	switch (name) {
		case 'schedule_updated':
			return [getScheduleQueryKey(), listScheduleChangesQueryKey()];
		case 'config_updated':
			return [getPublicConfigQueryKey(), getVotingStatusQueryKey()];
		case 'sync_run_updated':
			return [listSyncSourcesQueryKey()];
		case 'notifications_updated':
		case 'notification_created': {
			const inbox = [countUnreadNotificationsQueryKey(), listUserNotificationsQueryKey()];
			if (name === 'notifications_updated') return inbox;
			if (payload && 'type' in payload && payload.type === 'quest')
				return [...inbox, getQuestQueryKey(), listQuestHistoryQueryKey()];
			return inbox;
		}
		default:
			return [];
	}
}

function useNotificationAlerts() {
	const announcement = shallowRef('');
	const route = useRoute();
	const { user } = storeToRefs(useSessionStore());
	watch(
		() => user.value?.id,
		() => {
			announcement.value = '';
		}
	);
	async function notify(item: NotificationResponse) {
		const owner = user.value?.id;
		if (!owner) return;
		if (route.name === 'notifications') {
			announcement.value = m.notifications_announce_new({ title: item.title });
			return;
		}
		if ((await pushShowsOverOpenApp()) || owner !== user.value?.id) return;
		toast(item.title, { description: item.body });
	}
	return { announcement, notify };
}

function useEventConnection(onEvent: (name: SSEEventName, payload: SSEPayload) => void) {
	const queries = useQueryClient();
	const session = useSessionStore();
	const { reachable, user } = storeToRefs(session);
	const visible = useDocumentVisibility();
	const stream = useEventSource('/api/events', [], { withCredentials: true, immediate: false });
	const delay = shallowRef(1000);
	const retry = useTimeoutFn(open, delay, { immediate: false });
	const silence = shallowRef(15000);
	const watchdog = useTimeoutFn(restart, silence, { immediate: false });
	let connected = false;
	let catchUp = false;
	function close() {
		retry.stop();
		watchdog.stop();
		stream.close();
		catchUp ||= connected;
		connected = false;
	}
	function open() {
		close();
		if (!reachable.value || visible.value !== 'visible') return;
		silence.value = 15000;
		stream.open();
		watchdog.start();
	}
	function restart() {
		close();
		if (!reachable.value) return;
		void session.probe();
		retry.start();
		delay.value = Math.min(60000, delay.value * 2);
	}
	whenever(stream.error, restart);
	whenever(
		() => stream.status.value === 'OPEN',
		() => {
			silence.value = 5000;
			watchdog.start();
		}
	);
	watch([reachable, visible, () => user.value?.id], open, { immediate: true });
	// Use the native message event so consecutive identical signals both invalidate.
	useEventListener(stream.eventSource, ALL_SSE_EVENTS, (message) => {
		const name = message.type as SSEEventName;
		const payload = readEventPayload(name, message);
		if (payload === INVALID_PAYLOAD) return;
		if (name === 'connection_established') {
			connected = true;
			delay.value = 1000;
			if (catchUp) void queries.invalidateQueries();
			catchUp = false;
			if (payload && 'authenticated' in payload && payload.authenticated !== !!user.value)
				void session.reconnect();
		}
		if (!connected) return;
		onEvent(name, payload);
		silence.value = 45000;
		watchdog.start();
	});
}
export function useEvents() {
	const queries = useQueryClient();
	const { announcement, notify } = useNotificationAlerts();
	useEventConnection((name, payload) => {
		if (payload && 'title' in payload) void notify(payload);
		for (const queryKey of affectedQueries(name, payload))
			void queries.invalidateQueries({ queryKey });
	});
	return announcement;
}
