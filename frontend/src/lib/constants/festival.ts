import type { PublicConfigResponse } from '#lib/api/generated/index.js';

export const FALLBACK_CONFIG: Omit<PublicConfigResponse, 'deployment'> = {
	festivalStartsAt: '2027-03-13T11:30:00+03:00',
	festivalEndsAt: '2027-03-13T19:30:00+03:00',
	questEnabled: false,
	questMaxAward: 100,
	scheduleChangeoverSeconds: 30
};
