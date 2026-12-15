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
		festival_starts_at: fromEventDateTimeLocal(draft.festivalStart),
		festival_ends_at: fromEventDateTimeLocal(draft.festivalEnd),
		quest_enabled: draft.quest.enabled,
		quest_max_award: draft.quest.max_award,
		quest_cancel_window_minutes: draft.quest.cancel_window_minutes
	};
}
