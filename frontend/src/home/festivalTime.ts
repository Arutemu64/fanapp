import { m } from '#lib/paraglide/messages.js';

export function festivalTime(start: string, timezone?: string) {
	const options: Intl.DateTimeFormatOptions = {
		weekday: 'long',
		day: 'numeric',
		month: 'long',
		year: 'numeric',
		hour: '2-digit',
		minute: '2-digit',
		hourCycle: 'h23'
	};
	function formatter(timeZone: string) {
		return new Intl.DateTimeFormat('ru-RU', { ...options, timeZone });
	}
	let format;
	try {
		format = formatter(timezone || 'Europe/Moscow');
	} catch {
		format = formatter('Europe/Moscow');
	}
	const parts = format.formatToParts(new Date(start));
	const get = (type: Intl.DateTimeFormatPartTypes) =>
		parts.find((part) => part.type === type)?.value;
	return {
		date: `${get('day')} ${get('month')} ${get('year')}, ${get('weekday')}`,
		time: `${get('hour')}:${get('minute')}`
	};
}

export function countdown(remainingMs: number) {
	const totalSeconds = Math.max(0, Math.floor(remainingMs / 1000));
	const totalMinutes = Math.floor(totalSeconds / 60);
	const totalHours = Math.floor(totalMinutes / 60);
	return [
		{ value: Math.floor(totalHours / 24), label: m.unit_days },
		{ value: totalHours % 24, label: m.unit_hours },
		{ value: totalMinutes % 60, label: m.unit_minutes },
		{ value: totalSeconds % 60, label: m.unit_seconds }
	].map(({ value, label }) => ({
		value: String(value).padStart(2, '0'),
		label: label({ count: value })
	}));
}
