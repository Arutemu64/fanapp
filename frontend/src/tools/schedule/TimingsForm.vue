<script setup lang="ts">
import { useMutation, useQueryClient } from '@tanstack/vue-query';
import { reactive, shallowRef } from 'vue';
import { toast } from 'vue-sonner';

import type { ScheduleSettingsResponse } from '#lib/api/generated/index.js';

import { getApiErrorDetail } from '#lib/api/errors.js';
import {
	getPublicConfigQueryKey,
	getScheduleSettingsQueryKey,
	updateScheduleSettingsMutation
} from '#lib/api/generated/@tanstack/vue-query.gen.js';
import { m } from '#lib/paraglide/messages.js';

import { checkAnnouncementCooldown, checkChangeover } from './timingsValidation.js';
const props = defineProps<{ initial: ScheduleSettingsResponse }>();
const saved = shallowRef(props.initial);
const values = reactive({ ...props.initial });
const error = shallowRef('');
const client = useQueryClient();
const { mutate, isPending } = useMutation({
	...updateScheduleSettingsMutation(),
	onSuccess: () => {
		saved.value = { ...values };
		client.setQueryData(getScheduleSettingsQueryKey(), saved.value);
		void client.invalidateQueries({ queryKey: getPublicConfigQueryKey() });
		toast.success(m.schedule_timings_saved());
	},
	onError: (err) => (error.value = getApiErrorDetail(err) ?? m.schedule_timings_save_failed())
});
function submit() {
	error.value =
		checkAnnouncementCooldown(values.announcementCooldownSeconds) ||
		checkChangeover(values.changeoverSeconds);
	if (!error.value) mutate({ body: { ...values } });
}
</script>
<template>
	<form class="form-stack" novalidate @submit.prevent="submit" @input="error = ''">
		<label
			>{{ m.settings_timeout_label()
			}}<input
				v-model.number="values.announcementCooldownSeconds"
				class="field"
				type="number"
				inputmode="numeric"
				:disabled="isPending"
		/></label>
		<p class="hint">{{ m.settings_timeout_hint() }}</p>
		<label
			>{{ m.settings_changeover_label()
			}}<input
				v-model.number="values.changeoverSeconds"
				class="field"
				type="number"
				inputmode="numeric"
				:disabled="isPending"
		/></label>
		<p class="hint">{{ m.settings_changeover_hint() }}</p>
		<p v-if="error" role="alert">{{ error }}</p>
		<button
			type="submit"
			class="action"
			:disabled="
				isPending ||
				(values.changeoverSeconds === saved.changeoverSeconds &&
					values.announcementCooldownSeconds === saved.announcementCooldownSeconds)
			"
		>
			{{ isPending ? m.common_saving() : m.common_save() }}
		</button>
	</form>
</template>
