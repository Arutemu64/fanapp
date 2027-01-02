<script setup lang="ts">
import { BellRing, CircleAlert } from '@lucide/vue';
import { computed } from 'vue';

import { m } from '#lib/paraglide/messages.js';

import AlertDialogModal from '../components/ui/AlertDialogModal.vue';

const open = defineModel<boolean>('open', { default: false });

const {
	title,
	message,
	confirmLabel,
	confirmColor = 'primary',
	notifyTone = 'warning'
} = defineProps<{
	title: string;
	message: string;
	confirmLabel: string;
	confirmColor?: 'primary' | 'red';
	notifyTone?: 'warning' | 'muted';
}>();

const emit = defineEmits<{
	confirm: [];
}>();

const notifyMessage = computed(() =>
	notifyTone === 'warning' ? m.confirm_notify_push_warning() : m.confirm_notify_subscribers()
);

function handleConfirm() {
	open.value = false;
	emit('confirm');
}
</script>

<template>
	<AlertDialogModal v-model:open="open" :title="title" :icon="CircleAlert">
		<template #description>{{ message }}</template>

		<div
			class="flex items-start gap-2.5 rounded-xl border p-3 text-sm"
			:class="
				notifyTone === 'warning'
					? 'border-warning/30 bg-warning/10 text-warning'
					: 'border-border bg-muted/50 text-muted-foreground'
			"
		>
			<BellRing class="mt-0.5 size-4 shrink-0" aria-hidden="true" />
			<p>{{ notifyMessage }}</p>
		</div>

		<template #actions>
			<button
				type="button"
				class="action"
				:class="{ 'bg-destructive text-white hover:bg-destructive/90': confirmColor === 'red' }"
				@click="handleConfirm"
			>
				{{ confirmLabel }}
			</button>
		</template>
	</AlertDialogModal>
</template>
