import * as Sentry from '@sentry/sveltekit';
import { QueryClient, QueryObserver } from '@tanstack/svelte-query';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import type { NotificationDto } from '#lib/api/generated/index.js';

import { EventsClient } from './events.svelte';
import { isReachable, markReachable, probeReachability } from './reachability';

vi.mock('$app/env/public', () => ({ PUBLIC_API_URL: '/api' }));
vi.mock('@sentry/sveltekit', () => ({
	addBreadcrumb: vi.fn(),
	captureMessage: vi.fn()
}));
vi.mock(import('./reachability'), async (importOriginal) => ({
	...(await importOriginal()),
	probeReachability: vi.fn().mockResolvedValue(true)
}));

class FakeEventSource extends EventTarget {
	static readonly CONNECTING = 0;
	static instances: FakeEventSource[] = [];
	onopen: (() => void) | null = null;
	onerror: (() => void) | null = null;
	readyState = 2;
	closed = false;

	constructor(
		readonly url: string,
		readonly options: EventSourceInit
	) {
		super();
		FakeEventSource.instances.push(this);
	}

	close() {
		this.closed = true;
	}

	emit(type: string, data: unknown = {}) {
		this.emitRaw(type, JSON.stringify(data));
	}

	emitRaw(type: string, data: string) {
		this.dispatchEvent(new MessageEvent(type, { data }));
	}

	establish() {
		this.onopen?.();
		this.handshake();
	}

	handshake() {
		this.emit('connection_established', {
			server_time: '2026-12-01T10:00:00Z',
			authenticated: true,
			connection_id: 'connection-1'
		});
	}
}

let browserWindow: EventTarget;
let browserDocument: EventTarget & { visibilityState: DocumentVisibilityState };
let browserNavigator: { onLine: boolean };
let queryClient: QueryClient;
let client: EventsClient | undefined;

function start() {
	client = new EventsClient(queryClient);
	return client;
}

function currentSource(): FakeEventSource {
	const source = FakeEventSource.instances.at(-1);
	if (!source) throw new Error('Expected an EventSource to have been opened');
	return source;
}

function setVisibility(visibilityState: DocumentVisibilityState) {
	browserDocument.visibilityState = visibilityState;
	browserDocument.dispatchEvent(new Event('visibilitychange'));
}

function setOnline(onLine: boolean) {
	browserNavigator.onLine = onLine;
	browserWindow.dispatchEvent(new Event(onLine ? 'online' : 'offline'));
}

beforeEach(() => {
	vi.useFakeTimers();
	vi.clearAllMocks();
	vi.spyOn(Math, 'random').mockReturnValue(0.5);
	vi.spyOn(console, 'warn').mockImplementation(() => {});
	FakeEventSource.instances = [];
	browserWindow = new EventTarget();
	browserDocument = Object.assign(new EventTarget(), { visibilityState: 'visible' as const });
	browserNavigator = { onLine: true };
	vi.stubGlobal('window', browserWindow);
	vi.stubGlobal('document', browserDocument);
	vi.stubGlobal('navigator', browserNavigator);
	vi.stubGlobal('EventSource', FakeEventSource);
	queryClient = new QueryClient({ defaultOptions: { queries: { gcTime: Infinity } } });
	markReachable(true);
});

afterEach(() => {
	client?.destroy();
	client = undefined;
	queryClient.clear();
	vi.useRealTimers();
});

describe('EventsClient', () => {
	it('keeps waiting for a valid handshake without marking the backend reachable', () => {
		markReachable(false);
		const events = start();
		const handler = vi.fn();
		events.on('connection_established', handler);
		const source = currentSource();
		source.onopen?.();
		source.emit('connection_established', { connection_id: 'connection-1' });
		expect(isReachable()).toBe(false);
		expect(handler).not.toHaveBeenCalled();

		source.handshake();
		expect(isReachable()).toBe(true);
		expect(handler).toHaveBeenCalledOnce();
	});

	it('drops invalid notification payloads and delivers the next valid notification', () => {
		const events = start();
		const handler = vi.fn();
		const notification: NotificationDto = {
			id: 'notification-1',
			title: 'Напоминание',
			body: 'Начинается выступление',
			type: 'schedule_subscription',
			path: null,
			mailing_id: null,
			created_at: '2026-12-01T10:00:00Z',
			seen_at: null
		};
		events.on('notification_created', handler);
		const source = currentSource();
		source.establish();
		source.emitRaw('notification_created', '{ broken');
		source.emit('notification_created', null);
		source.emit('notification_created', { ...notification, type: 'unknown' });
		source.emit('notification_created', { ...notification, body: 42 });
		source.emit('notification_created', notification);
		expect(handler).toHaveBeenCalledExactlyOnceWith(notification);
	});

	it('delivers an empty schedule signal without a payload', () => {
		const events = start();
		const handler = vi.fn();
		events.on('schedule_updated', handler);
		const source = currentSource();
		source.establish();
		source.emit('schedule_updated', null);
		source.emit('schedule_updated');
		expect(handler).toHaveBeenCalledExactlyOnceWith(undefined);
	});

	it('opens a credentialed stream and marks the backend reachable on handshake', () => {
		const invalidateQueries = vi.spyOn(queryClient, 'invalidateQueries');
		markReachable(false);
		start();
		const source = currentSource();
		expect(source.url).toBe('/api/events');
		expect(source.options.withCredentials).toBe(true);

		source.onopen?.();
		expect(isReachable()).toBe(false);
		source.handshake();
		expect(isReachable()).toBe(true);
		expect(invalidateQueries).not.toHaveBeenCalled();
	});

	it('decodes named events, deduplicates subscriptions, and honors unsubscribe across reconnects', () => {
		const events = start();
		const handler = vi.fn();
		const removedHandler = vi.fn();
		const payload = {};
		events.on('sync_run_updated', handler);
		events.on('sync_run_updated', handler);
		events.on('sync_run_updated', removedHandler);
		const source = currentSource();
		source.establish();
		source.emit('sync_run_updated', payload);
		expect(handler).toHaveBeenCalledExactlyOnceWith(undefined);
		expect(removedHandler).toHaveBeenCalledExactlyOnceWith(undefined);

		events.off('sync_run_updated', removedHandler);
		source.onerror?.();
		vi.advanceTimersByTime(500);
		const replacement = currentSource();
		replacement.establish();
		replacement.emit('sync_run_updated', payload);
		expect(handler).toHaveBeenCalledTimes(2);
		expect(removedHandler).toHaveBeenCalledOnce();

		events.off('sync_run_updated', handler);
		replacement.emit('sync_run_updated', payload);
		expect(handler).toHaveBeenCalledTimes(2);
	});

	it('lets the browser reconnect and catches up once after the new handshake', () => {
		const invalidate = vi.spyOn(queryClient, 'invalidateQueries');
		start();
		const source = currentSource();
		source.establish();
		source.readyState = 0;
		source.onerror?.();
		vi.advanceTimersByTime(3000);
		expect(source.closed).toBe(false);
		expect(FakeEventSource.instances).toHaveLength(1);
		source.establish();
		source.handshake();
		expect(invalidate).toHaveBeenCalledOnce();
	});

	it('replaces a stalled native reconnect', () => {
		start();
		const source = currentSource();
		source.establish();
		source.readyState = 0;
		source.onerror?.();
		vi.advanceTimersByTime(15500);
		expect(source.closed).toBe(true);
		expect(FakeEventSource.instances).toHaveLength(2);
	});

	it('closes a dial that never opens and retries after a jittered delay', () => {
		start();
		const source = currentSource();
		vi.advanceTimersByTime(14_999);
		expect(source.closed).toBe(false);
		vi.advanceTimersByTime(1);
		expect(source.closed).toBe(true);
		expect(probeReachability).toHaveBeenCalledOnce();
		expect(FakeEventSource.instances).toHaveLength(1);
		vi.advanceTimersByTime(500);
		expect(FakeEventSource.instances).toHaveLength(2);
	});

	it('keeps the handshake deadline when a ping arrives before the handshake', () => {
		start();
		const source = currentSource();
		source.onopen?.();
		vi.advanceTimersByTime(4_999);
		source.emit('ping');
		expect(source.closed).toBe(false);
		vi.advanceTimersByTime(1);
		expect(source.closed).toBe(true);
		expect(Sentry.addBreadcrumb).toHaveBeenCalledWith(
			expect.objectContaining({ message: 'SSE dropped (handshake_timeout)' })
		);
	});

	it('extends the heartbeat deadline on ping after the handshake', () => {
		start();
		const source = currentSource();
		source.establish();
		vi.advanceTimersByTime(44_999);
		source.emit('ping');
		vi.advanceTimersByTime(44_999);
		expect(source.closed).toBe(false);
		vi.advanceTimersByTime(1);
		expect(source.closed).toBe(true);
	});

	it('catches up once after a silent stream reconnects while HTTP is healthy', async () => {
		const scheduleKey = ['schedule'];
		const notificationsKey = ['notifications'];
		const fetchSchedule = vi.fn(() => Promise.resolve('После перерыва'));
		queryClient.setQueryData(scheduleKey, 'До перерыва');
		queryClient.setQueryData(notificationsKey, []);
		const schedule = new QueryObserver(queryClient, {
			queryKey: scheduleKey,
			queryFn: fetchSchedule,
			staleTime: Infinity
		});
		const unsubscribe = schedule.subscribe(() => {});

		try {
			start();
			currentSource().establish();
			await vi.advanceTimersByTimeAsync(45_500);
			expect(isReachable()).toBe(true);
			expect(FakeEventSource.instances).toHaveLength(2);

			const replacement = currentSource();
			replacement.onopen?.();
			expect(schedule.getCurrentResult().data).toBe('До перерыва');
			expect(queryClient.getQueryState(notificationsKey)?.isInvalidated).toBe(false);

			replacement.handshake();
			await vi.advanceTimersByTimeAsync(0);
			expect(schedule.getCurrentResult().data).toBe('После перерыва');
			expect(queryClient.getQueryState(notificationsKey)?.isInvalidated).toBe(true);

			replacement.handshake();
			await vi.advanceTimersByTimeAsync(0);
			expect(fetchSchedule).toHaveBeenCalledOnce();
		} finally {
			unsubscribe();
		}
	});

	it('retries immediately when backend reachability recovers during backoff', () => {
		start();
		const source = currentSource();
		source.establish();
		markReachable(false);
		source.onerror?.();
		expect(FakeEventSource.instances).toHaveLength(1);

		markReachable(true);
		expect(FakeEventSource.instances).toHaveLength(2);
		vi.advanceTimersByTime(500);
		expect(FakeEventSource.instances).toHaveLength(2);
	});

	it('caps retry delays and reports a prolonged outage once while continuing to retry', () => {
		start();
		for (let attempt = 0; attempt < 10; attempt += 1) {
			currentSource().onerror?.();
			vi.advanceTimersToNextTimer();
		}
		expect(Sentry.captureMessage).not.toHaveBeenCalled();
		const source = currentSource();
		source.onerror?.();
		expect(Sentry.captureMessage).toHaveBeenCalledOnce();
		vi.advanceTimersByTime(29_999);
		expect(currentSource()).toBe(source);
		vi.advanceTimersByTime(1);
		expect(currentSource()).not.toBe(source);
		currentSource().onerror?.();
		expect(Sentry.captureMessage).toHaveBeenCalledOnce();
		vi.advanceTimersByTime(30_000);
		expect(FakeEventSource.instances).toHaveLength(13);
	});

	it('waits for the browser to come online before dialing and cancels retries when offline', () => {
		browserNavigator.onLine = false;
		start();
		expect(FakeEventSource.instances).toHaveLength(0);

		setOnline(true);
		currentSource().establish();
		currentSource().onerror?.();
		setOnline(false);
		vi.advanceTimersByTime(60_000);
		expect(FakeEventSource.instances).toHaveLength(1);
		setOnline(true);
		expect(FakeEventSource.instances).toHaveLength(2);
	});

	it('debounces auth restarts through reachability changes and ignores old stream errors', () => {
		const events = start();
		const source = currentSource();
		source.establish();
		events.restart();
		expect(source.closed).toBe(true);
		vi.advanceTimersByTime(200);
		events.restart();
		markReachable(false);
		markReachable(true);
		vi.advanceTimersByTime(249);
		expect(FakeEventSource.instances).toHaveLength(1);
		vi.advanceTimersByTime(1);
		const replacement = currentSource();
		source.onerror?.();
		expect(FakeEventSource.instances).toHaveLength(2);
		expect(replacement.closed).toBe(false);
		expect(probeReachability).not.toHaveBeenCalled();
	});

	it('pauses after the hidden grace period even if the client starts in a hidden tab', () => {
		browserDocument.visibilityState = 'hidden';
		start();
		const source = currentSource();
		source.establish();
		vi.advanceTimersByTime(30_000);
		source.emit('ping');
		vi.advanceTimersByTime(29_999);
		expect(source.closed).toBe(false);
		vi.advanceTimersByTime(1);
		expect(source.closed).toBe(true);
	});

	it('defers an auth restart while paused and reconnects when visible', () => {
		const invalidateQueries = vi.spyOn(queryClient, 'invalidateQueries');
		const events = start();
		const source = currentSource();
		source.establish();
		setVisibility('hidden');
		vi.advanceTimersByTime(30_000);
		source.emit('ping');
		vi.advanceTimersByTime(30_000);
		expect(source.closed).toBe(true);

		events.restart();
		vi.advanceTimersByTime(250);
		expect(FakeEventSource.instances).toHaveLength(1);
		setVisibility('visible');
		expect(FakeEventSource.instances).toHaveLength(2);
		currentSource().establish();
		expect(invalidateQueries).not.toHaveBeenCalled();
	});

	it('redials a silent stream immediately on foregrounding before the heartbeat deadline', () => {
		const invalidateQueries = vi.spyOn(queryClient, 'invalidateQueries');
		start();
		const source = currentSource();
		source.establish();
		setVisibility('hidden');
		vi.advanceTimersByTime(30_001);
		setVisibility('visible');
		expect(source.closed).toBe(true);
		expect(FakeEventSource.instances).toHaveLength(2);
		currentSource().establish();
		expect(invalidateQueries).toHaveBeenCalledOnce();
	});

	it('preserves pending catch-up when a transport outage overlaps the background pause', () => {
		const invalidateQueries = vi.spyOn(queryClient, 'invalidateQueries');
		start();
		const source = currentSource();
		source.establish();
		setVisibility('hidden');
		vi.advanceTimersByTime(30_000);
		source.emit('ping');
		vi.advanceTimersByTime(29_900);
		source.onerror?.();
		vi.advanceTimersByTime(100);
		setVisibility('visible');
		currentSource().establish();
		expect(invalidateQueries).toHaveBeenCalledOnce();
	});

	it('cancels retries and visibility work when destroyed', () => {
		const events = start();
		const source = currentSource();
		setVisibility('hidden');
		source.onerror?.();
		events.destroy();
		client = undefined;
		expect(source.closed).toBe(true);
		expect(vi.getTimerCount()).toBe(0);

		setVisibility('visible');
		setVisibility('hidden');
		setOnline(false);
		setOnline(true);
		markReachable(false);
		markReachable(true);
		events.restart();
		expect(vi.getTimerCount()).toBe(0);
		expect(FakeEventSource.instances).toHaveLength(1);
	});
});
