import type { PublicConfigResponse } from './generated/index.js';
export function validateFestivalDates(data: unknown): Promise<void> {
	const config = data as Partial<PublicConfigResponse> | null;
	const start = Date.parse(config?.festivalStartsAt ?? '');
	const end = Date.parse(config?.festivalEndsAt ?? '');
	if (!(start < end)) return Promise.reject(new Error('Invalid festival dates'));
	return Promise.resolve();
}
