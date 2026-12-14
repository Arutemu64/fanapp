// Deployment-wide, independent of login state. A legacy offline cache has no zone.
let configured = $state<string>();

export function setEventTimeZone(timeZone: string | undefined) {
	if (timeZone === configured) return;
	try {
		if (timeZone) new Intl.DateTimeFormat('ru-RU', { timeZone });
		configured = timeZone || undefined;
	} catch {
		configured = undefined;
	}
}

export function eventTimeZone() {
	return configured;
}

export function eventFormatter(locale: string, options: Intl.DateTimeFormatOptions) {
	let zone: string | undefined;
	let cached: Intl.DateTimeFormat | undefined;
	return () => {
		const timeZone = configured ?? 'Europe/Moscow';
		if (!cached || zone !== timeZone) {
			cached = new Intl.DateTimeFormat(locale, { ...options, timeZone });
			zone = timeZone;
		}
		return cached;
	};
}
