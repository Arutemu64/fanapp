import type { AppSettingsDto } from '#lib/api/generated/index.js';

import { getApiErrorDetail, getApiFieldError } from '#lib/api/errors.js';
import { m } from '#lib/paraglide/messages.js';
import { toEventDateTimeLocal } from '#lib/utils/formatters.js';

import type { SettingsDraft } from './settingsPayload';

import {
	checkFestivalEnd,
	checkFestivalStart,
	checkQuestCancelWindow,
	checkQuestMaxAward
} from './settingsValidation';

type FieldName = 'festivalStart' | 'festivalEnd' | 'questMaxAward' | 'questCancelWindow';

export class SettingsForm {
	private baseline: SettingsDraft;
	festivalStart = $state('');
	festivalEnd = $state('');
	questEnabled = $state(false);
	questMaxAward = $state<number>();
	questCancelWindow = $state<number>();
	submitError = $state('');
	private touched = $state<Partial<Record<FieldName, boolean>>>({});
	private serverErrors = $state<Partial<Record<FieldName, string>>>({});

	constructor(settings: AppSettingsDto) {
		this.festivalStart = toEventDateTimeLocal(settings.festival_starts_at);
		this.festivalEnd = toEventDateTimeLocal(settings.festival_ends_at);
		this.questEnabled = settings.quest_enabled;
		this.questMaxAward = settings.quest_max_award;
		this.questCancelWindow = settings.quest_cancel_window_minutes;
		this.baseline = $state.raw({
			festivalStart: this.festivalStart,
			festivalEnd: this.festivalEnd,
			quest: {
				enabled: this.questEnabled,
				max_award: this.questMaxAward,
				cancel_window_minutes: this.questCancelWindow
			}
		});
	}

	hasChanges = $derived.by(() => {
		const { festivalStart, festivalEnd, quest } = this.baseline;
		return (
			this.festivalStart !== festivalStart ||
			this.festivalEnd !== festivalEnd ||
			this.questEnabled !== quest.enabled ||
			this.questMaxAward !== quest.max_award ||
			this.questCancelWindow !== quest.cancel_window_minutes
		);
	});

	errors = $derived({
		festivalStart:
			this.serverErrors.festivalStart ||
			(this.touched.festivalStart ? checkFestivalStart(this.festivalStart) : ''),
		festivalEnd:
			this.serverErrors.festivalEnd ||
			(this.touched.festivalEnd ? checkFestivalEnd(this.festivalStart, this.festivalEnd) : ''),
		questMaxAward:
			this.serverErrors.questMaxAward ||
			(this.touched.questMaxAward ? checkQuestMaxAward(this.questMaxAward) : ''),
		questCancelWindow:
			this.serverErrors.questCancelWindow ||
			(this.touched.questCancelWindow ? checkQuestCancelWindow(this.questCancelWindow) : '')
	});

	touch(field: FieldName) {
		this.touched[field] = true;
	}

	edit(field: FieldName) {
		this.submitError = '';
		this.serverErrors[field] = '';
		if (field === 'festivalStart') this.serverErrors.festivalEnd = '';
	}

	submit(): SettingsDraft | null {
		this.submitError = '';
		this.serverErrors = {};
		this.touched = {
			festivalStart: true,
			festivalEnd: true,
			questMaxAward: true,
			questCancelWindow: true
		};
		if (
			Object.values(this.errors).some(Boolean) ||
			this.questMaxAward === undefined ||
			this.questCancelWindow === undefined
		) {
			return null;
		}
		return {
			festivalStart: this.festivalStart,
			festivalEnd: this.festivalEnd,
			quest: {
				enabled: this.questEnabled,
				max_award: this.questMaxAward,
				cancel_window_minutes: this.questCancelWindow
			}
		};
	}

	saved(submitted: SettingsDraft) {
		this.baseline = submitted;
		this.touched = {};
	}

	failed(error: unknown) {
		this.serverErrors = {
			festivalStart: getApiFieldError(error, 'festival_starts_at') ?? '',
			festivalEnd: getApiFieldError(error, 'festival_ends_at') ?? '',
			questMaxAward: getApiFieldError(error, 'quest_max_award') ?? '',
			questCancelWindow: getApiFieldError(error, 'quest_cancel_window_minutes') ?? ''
		};
		if (!Object.values(this.serverErrors).some(Boolean)) {
			this.submitError = getApiErrorDetail(error) ?? m.settings_save_failed();
		}
	}
}
