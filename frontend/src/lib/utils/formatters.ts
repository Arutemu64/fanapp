import { m } from '#lib/paraglide/messages.js';
import { eventFormatter } from '#lib/services/eventZone.js';

const SECONDS_IN_MINUTE = 60;
const SECONDS_IN_HOUR = 60 * SECONDS_IN_MINUTE;

export function formatEventNumber(number: number | null | undefined): string | null {
	if (number === null || number === undefined) return null;
	return String(number).padStart(3, '0');
}

export function formatDuration(seconds: number): string {
	const total = Math.max(0, Math.round(seconds));

	const hours = Math.floor(total / SECONDS_IN_HOUR);
	const minutes = Math.floor((total % SECONDS_IN_HOUR) / SECONDS_IN_MINUTE);
	const remainingSeconds = total % SECONDS_IN_MINUTE;

	const parts: string[] = [];
	if (hours > 0) {
		parts.push(m.duration_hours({ count: hours }));
	}
	if (minutes > 0) {
		parts.push(m.duration_minutes({ count: minutes }));
	}
	if (remainingSeconds > 0 || parts.length === 0) {
		parts.push(m.duration_seconds({ count: remainingSeconds }));
	}

	return parts.join(' ');
}

const festivalDateTimeFormatter = eventFormatter('ru-RU', {
	day: 'numeric',
	month: 'long',
	year: 'numeric',
	hour: '2-digit',
	minute: '2-digit',
	hourCycle: 'h23'
});

const festivalDateFormatter = eventFormatter('ru-RU', {
	weekday: 'long',
	day: 'numeric',
	month: 'long',
	year: 'numeric'
});

const festivalTimeFormatter = eventFormatter('ru-RU', {
	hour: '2-digit',
	minute: '2-digit',
	hourCycle: 'h23'
});

export function formatFestivalDate(value: string | number | Date): string {
	const parts = festivalDateFormatter().formatToParts(new Date(value));
	const get = (type: Intl.DateTimeFormatPartTypes) =>
		parts.find((part) => part.type === type)?.value ?? '';
	return `${get('day')} ${get('month')} ${get('year')}, ${get('weekday')}`;
}

export function formatFestivalTime(value: string | number | Date): string {
	return festivalTimeFormatter().format(new Date(value));
}

export function formatFestivalDateTime(value: string | number | Date): string {
	const parts = festivalDateTimeFormatter().formatToParts(new Date(value));
	const get = (type: Intl.DateTimeFormatPartTypes) =>
		parts.find((part) => part.type === type)?.value ?? '';
	return `${get('day')} ${get('month')} ${get('year')}, ${get('hour')}:${get('minute')}`;
}

const eventWallClockFormatter = eventFormatter('en-CA', {
	year: 'numeric',
	month: '2-digit',
	day: '2-digit',
	hour: '2-digit',
	minute: '2-digit',
	second: '2-digit',
	hourCycle: 'h23'
});

function eventWallClockParts(date: Date): Record<string, string> {
	const parts: Record<string, string> = {};
	for (const part of eventWallClockFormatter().formatToParts(date)) {
		parts[part.type] = part.value;
	}
	return parts;
}

function eventZoneOffsetMinutes(date: Date): number {
	const p = eventWallClockParts(date);
	const asUtc = Date.UTC(
		Number(p.year),
		Number(p.month) - 1,
		Number(p.day),
		Number(p.hour),
		Number(p.minute),
		Number(p.second)
	);
	return (asUtc - date.getTime()) / 60_000;
}

export function toEventDateTimeLocal(iso: string): string {
	const p = eventWallClockParts(new Date(iso));
	return `${p.year}-${p.month}-${p.day}T${p.hour}:${p.minute}`;
}

const DAY_MS = 86_400_000;

function localInstant(value: string): string | undefined {
	const naive = Date.parse(`${value}Z`);
	if (!Number.isFinite(naive)) return;
	// Sample both sides of a clock change. A gap has no match and a fold has two.
	const offsets = new Set(
		[naive - DAY_MS, naive + DAY_MS].map((ms) => eventZoneOffsetMinutes(new Date(ms)))
	);
	const matches = [...offsets]
		.map((offset) => new Date(naive - offset * 60_000).toISOString())
		.filter((iso) => toEventDateTimeLocal(iso) === value.slice(0, 16));
	return matches.length === 1 ? matches[0] : undefined;
}

export function isEventLocalTime(value: string): boolean {
	return localInstant(value) !== undefined;
}

export function fromEventDateTimeLocal(value: string): string {
	const instant = localInstant(value);
	if (!instant) throw new RangeError('Invalid or ambiguous venue time');
	return instant;
}

const eventDateTimeFormatter = eventFormatter('ru-RU', {
	day: '2-digit',
	month: '2-digit',
	year: 'numeric',
	hour: '2-digit',
	minute: '2-digit'
});

export function formatRelativeTime(
	value: string | number | Date,
	now: number = Date.now()
): string {
	const date = new Date(value);
	const diffSeconds = Math.floor((now - date.getTime()) / 1000);

	if (diffSeconds < 60) {
		return m.relative_just_now();
	}

	const diffMinutes = Math.floor(diffSeconds / 60);
	if (diffMinutes < 60) {
		return m.relative_minutes_ago({ count: diffMinutes });
	}

	const diffHours = Math.floor(diffMinutes / 60);
	if (diffHours < 24) {
		return m.relative_hours_ago({ count: diffHours });
	}

	return eventDateTimeFormatter().format(date);
}

const eventTimeFormatter = eventFormatter('ru-RU', {
	hour: '2-digit',
	minute: '2-digit'
});

const eventDayMonthFormatter = eventFormatter('ru-RU', {
	day: '2-digit',
	month: '2-digit'
});

const eventDayKeyFormatter = eventFormatter('en-CA', {
	year: 'numeric',
	month: '2-digit',
	day: '2-digit'
});

export function formatSyncedAt(timestamp: number, nowMs: number = Date.now()): string {
	const target = new Date(timestamp);
	const time = eventTimeFormatter().format(target);

	const now = new Date(nowMs);
	const yesterday = previousDayKey(eventDayKey(now));
	const targetDay = eventDayKeyFormatter().format(target);

	if (targetDay === eventDayKeyFormatter().format(now)) {
		return m.synced_today({ time });
	}
	if (targetDay === yesterday) {
		return m.synced_yesterday({ time });
	}
	return m.synced_on_date({ date: eventDayMonthFormatter().format(target), time });
}

const eventDayLongFormatter = eventFormatter('ru-RU', {
	day: 'numeric',
	month: 'long'
});

const eventDayLongWithYearFormatter = eventFormatter('ru-RU', {
	day: 'numeric',
	month: 'long',
	year: 'numeric'
});

export function eventDayKey(value: string | number | Date): string {
	return eventDayKeyFormatter().format(new Date(value));
}

export function previousDayKey(dayKey: string): string {
	const year = Number(dayKey.slice(0, 4));
	const month = Number(dayKey.slice(5, 7));
	const day = Number(dayKey.slice(8, 10));
	return new Date(Date.UTC(year, month - 1, day - 1)).toISOString().slice(0, 10);
}

export function formatDayHeading(value: string | number | Date, now: number = Date.now()): string {
	const target = new Date(value);
	const targetDay = eventDayKey(target);

	if (targetDay === eventDayKey(now)) {
		return m.day_today();
	}
	if (targetDay === previousDayKey(eventDayKey(now))) {
		return m.day_yesterday();
	}

	const sameYear = targetDay.slice(0, 4) === eventDayKey(now).slice(0, 4);
	if (sameYear) {
		return eventDayLongFormatter().format(target);
	}
	return eventDayLongWithYearFormatter()
		.format(target)
		.replace(/\s*г\.$/, '');
}

const UNTIL_ROUNDING_FROM_SECONDS = 10 * SECONDS_IN_MINUTE;
const UNTIL_ROUNDING_STEP_SECONDS = 5 * SECONDS_IN_MINUTE;

export function formatUntil(actsAhead: number, secondsAhead: number): string {
	if (secondsAhead <= 0) {
		return m.events_left({ count: actsAhead });
	}
	let rounded = Math.ceil(secondsAhead / SECONDS_IN_MINUTE) * SECONDS_IN_MINUTE;
	if (rounded >= UNTIL_ROUNDING_FROM_SECONDS) {
		rounded = Math.ceil(rounded / UNTIL_ROUNDING_STEP_SECONDS) * UNTIL_ROUNDING_STEP_SECONDS;
	}
	return m.events_left_time({ time: formatDuration(rounded) });
}
