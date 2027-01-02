<script setup lang="ts">
import { useMutation, useQueryClient } from '@tanstack/vue-query';
import { useFileDialog } from '@vueuse/core';
import { computed, shallowRef, useTemplateRef } from 'vue';

import { getApiErrorDetail } from '#lib/api/errors.js';
import {
	getScheduleQueryKey,
	importScheduleMutation
} from '#lib/api/generated/@tanstack/vue-query.gen.js';
import { m } from '#lib/paraglide/messages.js';

import RichMessage from '../../components/RichMessage.vue';
const columns = {
	type: m.import_column_type_description(),
	number: m.import_column_number_description(),
	title: m.import_column_title_description(),
	duration_seconds: m.import_column_duration_description(),
	nomination_title: m.import_column_nomination_description()
};
const client = useQueryClient();
const input = useTemplateRef('file');
const {
	files,
	onChange,
	reset: clearFile
} = useFileDialog({
	get input() {
		return input.value ?? undefined;
	},
	accept: '.xls,.xlsx',
	multiple: false
});
const file = computed(() => files.value?.[0]);
const error = shallowRef('');
onChange((selection) => {
	if (!selection) return;
	error.value = '';
	reset();
});
const { mutate, isPending, isSuccess, reset } = useMutation({
	...importScheduleMutation(),
	onSuccess: () => {
		clearFile();
		void client.invalidateQueries({ queryKey: getScheduleQueryKey() });
	},
	onError: (err) => (error.value = getApiErrorDetail(err) ?? m.import_failed())
});
function upload() {
	if (!file.value) {
		error.value = m.import_validation_file();
		return;
	}
	error.value = '';
	mutate({ body: { file: file.value } });
}
</script>

<template>
	<form class="form-stack" @submit.prevent="upload">
		<details class="panel space-y-3 px-4 pb-2">
			<summary class="cursor-pointer pt-3 pb-1 font-medium">{{ m.import_guide_title() }}</summary>
			<p>{{ m.import_guide_intro() }}</p>
			<dl class="divide-y">
				<div v-for="(description, name) in columns" :key="name" class="py-2">
					<dt class="font-mono">{{ name }}</dt>
					<dd class="hint">{{ description }}</dd>
				</div>
			</dl>
			<p class="hint">
				<RichMessage :parts="m.import_guide_columns.parts()"
					><template #col="{ text }"
						><code>{{ text }}</code></template
					></RichMessage
				>
			</p>
		</details>
		<a class="secondary" href="/schedule-template.xlsx" download>{{
			m.import_guide_download_template()
		}}</a>
		<p class="text-sm">
			<RichMessage :parts="m.import_guide_replaces.parts()"
				><template #strong="{ text }"
					><strong>{{ text }}</strong></template
				><template #col="{ text }"
					><code>{{ text }}</code></template
				></RichMessage
			>
		</p>
		<label
			class="relative cursor-pointer rounded-xl border border-input p-3 text-center focus-within:ring-2 focus-within:ring-ring"
		>
			{{ m.import_file_label() }}
			<input
				ref="file"
				type="file"
				class="absolute inset-0 size-full cursor-pointer opacity-0"
				:disabled="isPending"
			/>
		</label>
		<p v-if="file" class="hint">{{ m.import_selected_file({ name: file.name }) }}</p>
		<p class="hint">{{ m.import_formats_hint() }}</p>
		<p v-if="error" role="alert">{{ error }}</p>
		<p v-else-if="isSuccess" role="status">{{ m.import_done() }}</p>
		<button type="submit" class="action" :disabled="isPending">
			{{ isPending ? m.import_importing() : m.import_action() }}
		</button>
	</form>
</template>
