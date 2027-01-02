import { shallowRef } from 'vue';

// Deployment-wide, independent of login state. A legacy offline cache has no zone.
const configured = shallowRef<string>();

export function setEventTimeZone(timeZone: string | undefined) {
	if (timeZone === configured.value) return;
	try {
		if (timeZone) new Intl.DateTimeFormat('ru-RU', { timeZone });
		configured.value = timeZone || undefined;
	} catch {
		configured.value = undefined;
	}
}

export function eventTimeZone() {
	return configured.value;
}

export function eventFormatter(locale: string, options: Intl.DateTimeFormatOptions) {
	let zone: string | undefined;
	let cached: Intl.DateTimeFormat | undefined;
	return () => {
		const timeZone = configured.value ?? 'Europe/Moscow';
		if (!cached || zone !== timeZone) {
			cached = new Intl.DateTimeFormat(locale, { ...options, timeZone });
			zone = timeZone;
		}
		return cached;
	};
}
