import type {
	NotificationResponse,
	NotificationType,
	SseEventName
} from '#lib/api/generated/index.js';

interface EventsHandshakePayload {
	serverTime: string;
	authenticated: boolean;
	connectionId: string;
}

// Match the OpenAPI event names in both directions.
type EventPayloads<
	T extends Record<SseEventName, unknown> & Record<Exclude<keyof T, SseEventName>, never>
> = T;

type SSEEventMap = EventPayloads<{
	connection_established: EventsHandshakePayload;
	schedule_updated: undefined;
	notification_created: NotificationResponse;
	notifications_updated: undefined;
	sync_run_updated: undefined;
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

function readNotification(value: unknown): NotificationResponse | typeof INVALID_PAYLOAD {
	if (!isRecord(value)) return INVALID_PAYLOAD;
	const { id, title, body, type, path, mailingId, createdAt, seenAt } = value;
	if (
		typeof id !== 'string' ||
		typeof title !== 'string' ||
		typeof body !== 'string' ||
		!isNotificationType(type) ||
		!isNullableString(path) ||
		!isNullableString(mailingId) ||
		typeof createdAt !== 'string' ||
		!isNullableString(seenAt)
	) {
		return INVALID_PAYLOAD;
	}
	return { id, title, body, type, path, mailingId, createdAt, seenAt };
}

function readHandshake(value: unknown): EventsHandshakePayload | typeof INVALID_PAYLOAD {
	if (!isRecord(value)) return INVALID_PAYLOAD;
	const { serverTime, authenticated, connectionId } = value;
	if (
		typeof serverTime !== 'string' ||
		typeof authenticated !== 'boolean' ||
		typeof connectionId !== 'string'
	) {
		return INVALID_PAYLOAD;
	}
	return { serverTime, authenticated, connectionId };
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
	notifications_updated: readSignal,
	sync_run_updated: readSignal,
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
