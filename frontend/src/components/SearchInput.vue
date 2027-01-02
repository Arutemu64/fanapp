<script setup lang="ts">
import { Search, X } from '@lucide/vue';
import { useTemplateRef } from 'vue';

import { m } from '#lib/paraglide/messages.js';

const model = defineModel<string>({ default: '' });

defineProps<{
	label: string;
	placeholder: string;
	name?: string;
}>();
const inputEl = useTemplateRef<HTMLInputElement>('input');

function clear() {
	model.value = '';
	inputEl.value?.focus();
}
</script>

<template>
	<div
		class="flex min-h-11 items-center rounded-xl border border-input bg-background px-3 focus-within:ring-2 focus-within:ring-ring"
	>
		<Search class="size-4 shrink-0 text-muted-foreground" aria-hidden="true" />
		<input
			ref="input"
			v-model="model"
			type="search"
			:name="name"
			:aria-label="label"
			:placeholder="placeholder"
			autocomplete="off"
			autocapitalize="none"
			autocorrect="off"
			:spellcheck="false"
			enterkeyhint="search"
			class="min-h-11 min-w-0 flex-1 bg-transparent px-2.5 text-base outline-none"
		/>
		<button
			v-if="model"
			type="button"
			:aria-label="m.common_clear_search()"
			class="-mr-2 grid size-11 shrink-0 place-items-center rounded-lg text-muted-foreground hover:bg-accent hover:text-foreground"
			@click="clear"
		>
			<X class="size-4" aria-hidden="true" />
		</button>
	</div>
</template>
