<script setup lang="ts">
import { SwitchRoot, SwitchThumb } from 'reka-ui';
import { useId } from 'vue';

defineProps<{
	title: string;
	description?: string;
	checked: boolean;
	disabled?: boolean;
	blocked?: boolean;
}>();

const emit = defineEmits<{
	change: [checked: boolean];
}>();

const switchId = useId();
const descriptionId = useId();
</script>

<template>
	<div class="flex min-h-14 items-center justify-between gap-3 p-4">
		<div class="min-w-0 flex-1">
			<label :for="switchId" class="block font-medium text-foreground">
				{{ title }}
			</label>
			<p v-if="description" :id="descriptionId" class="hint mt-0.5">
				{{ description }}
			</p>
		</div>
		<SwitchRoot
			:id="switchId"
			:model-value="checked"
			:disabled="disabled"
			:aria-disabled="blocked || undefined"
			:aria-describedby="description ? descriptionId : undefined"
			class="relative inline-flex h-6 w-11 shrink-0 items-center rounded-full border-2 border-transparent transition-colors after:absolute after:inset-x-0 after:-inset-y-2.5 focus-visible:ring-2 focus-visible:ring-ring focus-visible:outline-none disabled:cursor-not-allowed disabled:opacity-55 aria-disabled:cursor-not-allowed aria-disabled:opacity-55 data-[state=checked]:bg-primary data-[state=unchecked]:bg-input"
			@update:model-value="emit('change', $event)"
		>
			<SwitchThumb
				class="pointer-events-none block size-5 rounded-full bg-background shadow-xs ring-0 transition-transform data-[state=checked]:translate-x-5 data-[state=unchecked]:translate-x-0"
			/>
		</SwitchRoot>
	</div>
</template>
