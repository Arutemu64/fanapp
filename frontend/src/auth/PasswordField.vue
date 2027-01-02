<script setup lang="ts">
import { Eye, EyeOff } from '@lucide/vue';
import { useFocus } from '@vueuse/core';
import { shallowRef, useTemplateRef } from 'vue';

import { m } from '#lib/paraglide/messages.js';
const value = defineModel<string>({ required: true });
const {
	focusOnMount = false,
	label,
	revealLabel,
	autocomplete,
	disabled
} = defineProps<{
	focusOnMount?: boolean;
	label: string;
	revealLabel: string;
	autocomplete: 'new-password' | 'current-password';
	disabled: boolean;
}>();
const visible = shallowRef(false);
useFocus(useTemplateRef('input'), { initialValue: focusOnMount });
</script>

<template>
	<div class="relative">
		<label
			>{{ label
			}}<input
				ref="input"
				v-model="value"
				class="field pr-12"
				:type="visible ? 'text' : 'password'"
				:autocomplete
				:disabled
				required
		/></label>
		<button
			type="button"
			class="absolute right-0 bottom-0 grid size-12 place-items-center rounded-xl"
			:aria-label="visible ? m.password_hide({ revealLabel }) : m.password_show({ revealLabel })"
			@click="visible = !visible"
		>
			<component :is="visible ? EyeOff : Eye" class="size-5" aria-hidden="true" />
		</button>
	</div>
</template>
