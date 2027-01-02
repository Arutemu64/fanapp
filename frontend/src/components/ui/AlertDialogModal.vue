<script setup lang="ts">
import type { Component } from 'vue';

import {
	AlertDialogCancel,
	AlertDialogContent,
	AlertDialogDescription,
	AlertDialogOverlay,
	AlertDialogPortal,
	AlertDialogRoot,
	AlertDialogTitle
} from 'reka-ui';

import { m } from '#lib/paraglide/messages.js';

const open = defineModel<boolean>('open', { default: false });

defineProps<{
	title: string;
	icon?: Component;
}>();
</script>

<template>
	<AlertDialogRoot v-model:open="open">
		<AlertDialogPortal>
			<AlertDialogOverlay
				class="fixed inset-0 z-(--z-overlay) bg-black/50 backdrop-blur-xs motion-safe:transition-opacity motion-safe:starting:opacity-0"
			/>
			<AlertDialogContent
				class="fixed top-1/2 left-1/2 z-(--z-overlay) flex w-[calc(100%-2rem)] max-w-md -translate-1/2 flex-col gap-3 rounded-2xl border bg-background p-5 shadow-xl sm:p-6"
			>
				<AlertDialogTitle class="flex items-center gap-2 text-section">
					<component
						:is="icon"
						v-if="icon"
						class="size-5 shrink-0 text-muted-foreground"
						aria-hidden="true"
					/>
					{{ title }}
				</AlertDialogTitle>
				<AlertDialogDescription class="text-sm leading-relaxed text-muted-foreground">
					<slot name="description" />
				</AlertDialogDescription>
				<slot />
				<div class="mt-1 flex flex-col-reverse gap-2 sm:flex-row sm:justify-end">
					<AlertDialogCancel class="secondary">{{ m.common_cancel() }}</AlertDialogCancel>
					<slot name="actions" />
				</div>
			</AlertDialogContent>
		</AlertDialogPortal>
	</AlertDialogRoot>
</template>
