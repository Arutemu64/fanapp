<script setup lang="ts">
import { useMutation, useQueryClient } from '@tanstack/vue-query';
import { computed, reactive, shallowRef } from 'vue';
import { toast } from 'vue-sonner';

import type { AppSettingsResponse } from '#lib/api/generated/index.js';

import { getApiErrorDetail, getApiFieldError } from '#lib/api/errors.js';
import {
	getPublicConfigQueryKey,
	getSettingsQueryKey,
	updateSettingsMutation
} from '#lib/api/generated/@tanstack/vue-query.gen.js';
import { m } from '#lib/paraglide/messages.js';
import { toEventDateTimeLocal } from '#lib/utils/formatters.js';

import SwitchRow from '../../components/ui/SwitchRow.vue';
import { buildSettingsPayload, type SettingsDraft } from './settingsPayload.js';
import {
	checkFestivalEnd,
	checkFestivalStart,
	checkQuestCancelWindow,
	checkQuestMaxAward
} from './settingsValidation.js';
const props = defineProps<{ initial: AppSettingsResponse; zone: string }>();
const client = useQueryClient();
const draft = reactive<SettingsDraft>({
	festivalStart: toEventDateTimeLocal(props.initial.festivalStartsAt),
	festivalEnd: toEventDateTimeLocal(props.initial.festivalEndsAt),
	festEngineEnabled: props.initial.festEngineEnabled,
	quest: {
		enabled: props.initial.questEnabled,
		max_award: props.initial.questMaxAward,
		cancel_window_minutes: props.initial.questCancelWindowMinutes
	}
});
const saved = shallowRef(JSON.stringify(draft));
const isUnchanged = computed(() => saved.value === JSON.stringify(draft));
const engine = shallowRef(draft.festEngineEnabled);
const error = shallowRef('');
const touched = reactive({ start: false, end: false, max: false, window: false });
const errors = computed(() => ({
	start: checkFestivalStart(draft.festivalStart),
	end: checkFestivalEnd(draft.festivalStart, draft.festivalEnd),
	max: checkQuestMaxAward(draft.quest.max_award),
	window: checkQuestCancelWindow(draft.quest.cancel_window_minutes)
}));
const { mutate, isPending } = useMutation({
	...updateSettingsMutation(),
	onSuccess: () => {
		saved.value = JSON.stringify(draft);
		engine.value = draft.festEngineEnabled;
		toast.success(m.settings_saved());
		void client.invalidateQueries({ queryKey: getSettingsQueryKey() });
		void client.invalidateQueries({ queryKey: getPublicConfigQueryKey() });
	},
	onError: (err) => {
		const fields = [
			'festivalStartsAt',
			'festivalEndsAt',
			'questMaxAward',
			'questCancelWindowMinutes'
		];
		error.value =
			fields.map((field) => getApiFieldError(err, field)).find(Boolean) ??
			getApiErrorDetail(err) ??
			m.settings_save_failed();
	}
});
function submit() {
	error.value = '';
	Object.assign(touched, { start: true, end: true, max: true, window: true });
	if (Object.values(errors.value).some(Boolean)) return;
	mutate({ body: buildSettingsPayload(draft, draft.festEngineEnabled !== engine.value) });
}
</script>
<template>
	<form class="form-stack" novalidate @submit.prevent="submit" @input="error = ''">
		<fieldset :disabled="isPending" class="panel form-stack min-w-0 p-4">
			<h2 class="text-section">{{ m.settings_festival_section() }}</h2>
			<label
				>{{ m.settings_start_label()
				}}<input
					v-model="draft.festivalStart"
					type="datetime-local"
					class="field min-w-0"
					:aria-invalid="touched.start && !!errors.start"
					@blur="touched.start = true"
			/></label>
			<p v-if="touched.start && errors.start" role="alert">{{ errors.start }}</p>
			<p class="hint">{{ m.settings_start_hint({ zone }) }}</p>
			<label
				>{{ m.settings_end_label()
				}}<input
					v-model="draft.festivalEnd"
					type="datetime-local"
					class="field min-w-0"
					:aria-invalid="touched.end && !!errors.end"
					@blur="touched.end = true"
			/></label>
			<p v-if="touched.end && errors.end" role="alert">{{ errors.end }}</p>
			<p class="hint">{{ m.settings_end_hint() }}</p>
			<SwitchRow
				class="-mx-4"
				:title="m.settings_fest_engine_label()"
				:description="m.settings_fest_engine_hint()"
				:checked="draft.festEngineEnabled"
				@change="draft.festEngineEnabled = $event"
			/>
		</fieldset>
		<fieldset :disabled="isPending" class="panel form-stack min-w-0 p-4">
			<h2 class="text-section">{{ m.quest_title() }}</h2>
			<SwitchRow
				class="-mx-4"
				:title="m.settings_quest_enabled_label()"
				:description="m.settings_quest_enabled_hint()"
				:checked="draft.quest.enabled"
				@change="draft.quest.enabled = $event"
			/>
			<label
				>{{ m.settings_quest_max_label()
				}}<input
					v-model.number="draft.quest.max_award"
					type="number"
					inputmode="numeric"
					class="field"
					@blur="touched.max = true"
			/></label>
			<p v-if="touched.max && errors.max" role="alert">{{ errors.max }}</p>
			<p v-else class="hint">{{ m.settings_quest_max_hint() }}</p>
			<label
				>{{ m.settings_quest_window_label()
				}}<input
					v-model.number="draft.quest.cancel_window_minutes"
					type="number"
					inputmode="numeric"
					class="field"
					@blur="touched.window = true"
			/></label>
			<p v-if="touched.window && errors.window" role="alert">{{ errors.window }}</p>
			<p v-else class="hint">{{ m.settings_quest_window_hint() }}</p>
		</fieldset>
		<p v-if="error" role="alert">{{ error }}</p>
		<button type="submit" class="action" :disabled="isPending || isUnchanged">
			{{ isPending ? m.common_saving() : m.common_save() }}
		</button>
	</form>
</template>
