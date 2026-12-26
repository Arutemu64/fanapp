import type { QueryClient } from '@tanstack/svelte-query';

import * as Sentry from '@sentry/sveltekit';
import { createContext } from 'svelte';

import { API_BASE_URL } from '#lib/constants/api.js';
import {
	isReachable,
	markReachable,
	onReachableChange,
	probeReachability
} from '#lib/services/reachability.js';

import type { SSEEventName, SSEHandler } from './eventsPayloads.js';

import { ALL_SSE_EVENTS, INVALID_PAYLOAD, readEventPayload } from './eventsPayloads.js';

export type { SSEEventName, SSEHandler } from './eventsPayloads.js';

const [getEvents, setEvents] = createContext<EventsClient>();

const MAX_RECONNECT_DELAY_MS = 60000;
const REPORT_AFTER_ATTEMPTS = 10;
const RESTART_DEBOUNCE_MS = 250;
const DIAL_TIMEOUT_MS = 15000;
const HANDSHAKE_TIMEOUT_MS = 5000;
const HEARTBEAT_TIMEOUT_MS = 45000;
const STALE_ON_RESUME_MS = 30000;
const HIDDEN_PAUSE_GRACE_MS = 60000;

export class EventsClient {
	#source: EventSource | null = null;
	#reconnectAttempts = 0;
	#dialTimerId: ReturnType<typeof setTimeout> | null = null;
	#watchdogId: ReturnType<typeof setTimeout> | null = null;
	#visibilityTimerId: ReturnType<typeof setTimeout> | null = null;
	#lastEventAt = 0;
	#handshakeReceived = false;
	#needsCatchUp = false;
	readonly #queryClient: QueryClient;
	#pausedForVisibility = false;
	#destroyed = false;
	#failureReported = false;
	readonly #unsubscribeReachable: () => void;

	/* eslint-disable svelte/prefer-svelte-reactivity -- subscriptions never render */
	readonly #listeners: { [K in SSEEventName]: Set<SSEHandler<K>> } = {
		connection_established: new Set(),
		schedule_updated: new Set(),
		config_updated: new Set(),
		sync_run_updated: new Set(),
		notification_created: new Set(),
		notifications_updated: new Set(),
		ping: new Set()
	};
	/* eslint-enable svelte/prefer-svelte-reactivity */

	constructor(queryClient: QueryClient) {
		this.#queryClient = queryClient;
		window.addEventListener('offline', this.#handleOffline);
		window.addEventListener('online', this.#handleOnline);
		document.addEventListener('visibilitychange', this.#handleVisibilityChange);
		this.#unsubscribeReachable = onReachableChange(this.#handleReachableChange);
		this.#handleVisibilityChange();
		this.#connect();
	}

	on<K extends SSEEventName>(event: K, handler: SSEHandler<K>) {
		this.#listeners[event].add(handler);
	}

	off<K extends SSEEventName>(event: K, handler: SSEHandler<K>) {
		this.#listeners[event].delete(handler);
	}

	restart() {
		if (this.#destroyed) return;
		this.#closeSource();
		this.#reconnectAttempts = 0;
		this.#scheduleDial(RESTART_DEBOUNCE_MS);
	}

	destroy() {
		this.#destroyed = true;
		this.#closeSource();
		this.#clearDialTimer();
		this.#clearVisibilityTimer();
		window.removeEventListener('offline', this.#handleOffline);
		window.removeEventListener('online', this.#handleOnline);
		document.removeEventListener('visibilitychange', this.#handleVisibilityChange);
		this.#unsubscribeReachable();
	}

	#connect() {
		if (this.#destroyed || this.#source) return;
		this.#clearDialTimer();

		if (this.#pausedForVisibility || !navigator.onLine) return;

		const source = new EventSource(`${API_BASE_URL}/events`, { withCredentials: true });
		this.#source = source;
		this.#lastEventAt = Date.now();
		this.#handshakeReceived = false;
		this.#armWatchdog(DIAL_TIMEOUT_MS, 'dial_timeout');

		source.onopen = () => {
			if (this.#source === source) this.#armWatchdog(HANDSHAKE_TIMEOUT_MS, 'handshake_timeout');
		};
		source.onerror = () => {
			if (this.#source !== source) return;
			// A browser retry reuses this source. Bound it just like a fresh dial.
			if (source.readyState !== EventSource.CONNECTING || !this.#handshakeReceived) {
				this.#dropAndRetry('transport_error');
				return;
			}
			this.#handshakeReceived = false;
			this.#needsCatchUp = true;
			this.#armWatchdog(DIAL_TIMEOUT_MS, 'dial_timeout');
			void probeReachability();
		};

		for (const event of ALL_SSE_EVENTS) {
			source.addEventListener(event, (message) => {
				if (source === this.#source) this.#receive(event, message);
			});
		}
	}

	#receive(event: SSEEventName, message: Event) {
		const data = readEventPayload(event, message);
		if (data === INVALID_PAYLOAD) return;
		if (event === 'connection_established') this.#handleHandshake();
		if (!this.#handshakeReceived) return;
		this.#lastEventAt = Date.now();
		this.#armWatchdog(HEARTBEAT_TIMEOUT_MS, 'heartbeat_silence');
		this.#dispatch(event, data);
	}

	#dispatch<K extends SSEEventName>(event: K, data: Parameters<SSEHandler<K>>[0]) {
		this.#listeners[event].forEach((handler) => handler(data));
	}

	#resume() {
		this.#closeSource();
		this.#reconnectAttempts = 0;
		this.#connect();
	}

	#suspend() {
		this.#closeSource();
		this.#clearDialTimer();
	}

	readonly #handleOffline = () => {
		this.#needsCatchUp = true;
		this.#suspend();
	};

	readonly #handleOnline = () => {
		this.#needsCatchUp = true;
		if (!this.#pausedForVisibility) this.#resume();
	};

	readonly #handleVisibilityChange = () => {
		if (document.visibilityState === 'hidden') {
			if (this.#pausedForVisibility || this.#visibilityTimerId) return;
			this.#visibilityTimerId = setTimeout(() => {
				this.#visibilityTimerId = null;
				this.#pausedForVisibility = true;
				this.#suspend();
			}, HIDDEN_PAUSE_GRACE_MS);
			return;
		}

		this.#clearVisibilityTimer();
		if (this.#pausedForVisibility) {
			this.#pausedForVisibility = false;
			this.#resume();
			return;
		}

		const silentForMs = Date.now() - this.#lastEventAt;
		if (this.#source && silentForMs > STALE_ON_RESUME_MS) {
			this.#needsCatchUp = true;
			this.#resume();
		}
	};

	readonly #handleReachableChange = () => {
		if (isReachable() && this.#dialTimerId !== null && this.#reconnectAttempts > 0) this.#resume();
	};

	#handleHandshake() {
		if (this.#handshakeReceived) return;
		this.#handshakeReceived = true;
		markReachable(true);
		this.#reconnectAttempts = 0;
		this.#failureReported = false;
		Sentry.addBreadcrumb({
			category: 'sse',
			level: 'info',
			message: this.#needsCatchUp ? 'SSE reconnected' : 'SSE connected'
		});

		if (this.#needsCatchUp) {
			this.#needsCatchUp = false;
			void this.#queryClient.invalidateQueries();
		}
	}

	#armWatchdog(timeoutMs: number, reason: string) {
		this.#clearWatchdog();
		this.#watchdogId = setTimeout(() => {
			this.#watchdogId = null;
			console.warn(`SSE ${reason}, reconnecting...`);
			this.#dropAndRetry(reason);
		}, timeoutMs);
	}

	#dropAndRetry(reason: string) {
		this.#closeSource();
		this.#needsCatchUp = true;

		Sentry.addBreadcrumb({
			category: 'sse',
			level: 'warning',
			message: `SSE dropped (${reason})`,
			data: { reason, attempts: this.#reconnectAttempts }
		});

		void probeReachability();

		if (this.#reconnectAttempts >= REPORT_AFTER_ATTEMPTS && !this.#failureReported) {
			this.#failureReported = true;
			Sentry.captureMessage('SSE stream failed after retries', {
				level: 'warning',
				tags: { sse_outcome: 'failed', sse_reason: reason },
				extra: { attempts: this.#reconnectAttempts }
			});
		}

		const ceilingMs = Math.min(1000 * 2 ** this.#reconnectAttempts, MAX_RECONNECT_DELAY_MS);
		this.#reconnectAttempts++;
		this.#scheduleDial(Math.random() * ceilingMs);
	}

	#scheduleDial(delayMs: number) {
		this.#clearDialTimer();
		this.#dialTimerId = setTimeout(() => {
			this.#dialTimerId = null;
			this.#connect();
		}, delayMs);
	}

	#closeSource() {
		this.#clearWatchdog();
		this.#source?.close();
		this.#source = null;
	}

	#clearDialTimer() {
		if (!this.#dialTimerId) return;
		clearTimeout(this.#dialTimerId);
		this.#dialTimerId = null;
	}

	#clearWatchdog() {
		if (!this.#watchdogId) return;
		clearTimeout(this.#watchdogId);
		this.#watchdogId = null;
	}

	#clearVisibilityTimer() {
		if (!this.#visibilityTimerId) return;
		clearTimeout(this.#visibilityTimerId);
		this.#visibilityTimerId = null;
	}
}

export function setEventsClient(queryClient: QueryClient): EventsClient {
	const client = new EventsClient(queryClient);
	setEvents(client);
	return client;
}

export function getEventsClient(): EventsClient {
	return getEvents();
}
