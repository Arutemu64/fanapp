import type { NotificationDto, NotificationType, SseEventName } from '#lib/api/generated/index.js';

interface EventsHandshakePayload {
	server_time: string;
	authenticated: boolean;
	connection_id: string;
}

interface SyncRunUpdatedPayload {
	source: string;
	status: string;
}

// Match the OpenAPI event names in both directions.
type EventPayloads<
	T extends Record<SseEventName, unknown> & Record<Exclude<keyof T, SseEventName>, never>
> = T;

type SSEEventMap = EventPayloads<{
	connection_established: EventsHandshakePayload;
	schedule_updated: undefined;
	notification_created: NotificationDto;
	sync_run_updated: SyncRunUpdatedPayload;
	config_updated: undefined;
	ping: undefined;
}>;

export type SSEEventName = SseEventName;
export type SSEHandler<K extends SSEEventName> = (data: SSEEventMap[K]) => void;

export const INVALID_PAYLOAD = Symbol('invalid SSE payload');

const NOTIFICATION_TYPES = {
	default: true,
	schedule_change: true,
	schedule_subscription: true,
	message: true,
	quest: true,
	broadcast: true,
	test: true
} satisfies Record<NotificationType, true>;

function isRecord(value: unknown): value is Record<string, unknown> {
	return typeof value === 'object' && value !== null && !Array.isArray(value);
}

function isNullableString(value: unknown): value is string | null {
	return value === null || typeof value === 'string';
}

function isNotificationType(value: unknown): value is NotificationType {
	return typeof value === 'string' && Object.hasOwn(NOTIFICATION_TYPES, value);
}

function readNotification(value: unknown): NotificationDto | typeof INVALID_PAYLOAD {
	if (!isRecord(value)) return INVALID_PAYLOAD;
	const { id, title, body, type, path, mailing_id, created_at, seen_at } = value;
	if (
		typeof id !== 'string' ||
		typeof title !== 'string' ||
		typeof body !== 'string' ||
		!isNotificationType(type) ||
		!isNullableString(path) ||
		!isNullableString(mailing_id) ||
		typeof created_at !== 'string' ||
		!isNullableString(seen_at)
	) {
		return INVALID_PAYLOAD;
	}
	return { id, title, body, type, path, mailing_id, created_at, seen_at };
}

function readHandshake(value: unknown): EventsHandshakePayload | typeof INVALID_PAYLOAD {
	if (!isRecord(value)) return INVALID_PAYLOAD;
	const { server_time, authenticated, connection_id } = value;
	if (
		typeof server_time !== 'string' ||
		typeof authenticated !== 'boolean' ||
		typeof connection_id !== 'string'
	) {
		return INVALID_PAYLOAD;
	}
	return { server_time, authenticated, connection_id };
}

function readSyncRun(value: unknown): SyncRunUpdatedPayload | typeof INVALID_PAYLOAD {
	if (!isRecord(value)) return INVALID_PAYLOAD;
	const { source, status } = value;
	if (typeof source !== 'string' || typeof status !== 'string') return INVALID_PAYLOAD;
	return { source, status };
}

function readSignal(value: unknown): undefined | typeof INVALID_PAYLOAD {
	if (value === undefined || isRecord(value)) return undefined;
	return INVALID_PAYLOAD;
}

const PAYLOAD_READERS: {
	[K in SSEEventName]: (value: unknown) => SSEEventMap[K] | typeof INVALID_PAYLOAD;
} = {
	connection_established: readHandshake,
	schedule_updated: readSignal,
	notification_created: readNotification,
	sync_run_updated: readSyncRun,
	config_updated: readSignal,
	ping: readSignal
};

export const ALL_SSE_EVENTS = Object.keys(PAYLOAD_READERS) as SSEEventName[];

export function readEventPayload<K extends SSEEventName>(
	event: K,
	message: Event
): SSEEventMap[K] | typeof INVALID_PAYLOAD {
	if (!(message instanceof MessageEvent)) return INVALID_PAYLOAD;
	const raw: unknown = message.data;
	if (typeof raw !== 'string') return INVALID_PAYLOAD;

	let data: unknown;
	try {
		data = raw === '' ? undefined : JSON.parse(raw);
	} catch {
		return INVALID_PAYLOAD;
	}
	return PAYLOAD_READERS[event](data);
}
