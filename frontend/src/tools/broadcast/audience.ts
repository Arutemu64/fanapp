import type { UserRole } from '#lib/api/generated/index.js';

import { m } from '#lib/paraglide/messages.js';
export const audience: Record<UserRole, () => string> = {
	visitor: m.audience_visitors,
	participant: m.audience_participants,
	volunteer: m.audience_volunteers,
	organizer: m.audience_organizers
};
