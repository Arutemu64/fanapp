import type { UpdateSettingsData } from '#lib/api/generated/index.js';

import { fromEventDateTimeLocal } from '#lib/utils/formatters.js';

export interface SettingsDraft {
	festivalStart: string;
	festivalEnd: string;
	quest: {
		enabled: boolean;
		max_award: number;
		cancel_window_minutes: number;
	};
}

export function buildSettingsPayload(draft: SettingsDraft): UpdateSettingsData['body'] {
	return {
		festivalStartsAt: fromEventDateTimeLocal(draft.festivalStart),
		festivalEndsAt: fromEventDateTimeLocal(draft.festivalEnd),
		questEnabled: draft.quest.enabled,
		questMaxAward: draft.quest.max_award,
		questCancelWindowMinutes: draft.quest.cancel_window_minutes
	};
}
