<script setup lang="ts">
import { X } from '@lucide/vue';
import {
	DialogClose,
	DialogDescription,
	DialogOverlay,
	DialogPortal,
	DialogTitle,
	DialogContent as RekaDialogContent
} from 'reka-ui';

import { m } from '#lib/paraglide/messages.js';

defineProps<{ title: string; description: string }>();
</script>

<template>
	<DialogPortal>
		<DialogOverlay
			class="fixed inset-0 z-(--z-overlay) bg-black/50 backdrop-blur-xs motion-safe:transition-opacity motion-safe:starting:opacity-0"
		/>
		<RekaDialogContent
			class="fixed inset-x-0 bottom-0 z-(--z-overlay) flex max-h-[calc(100dvh-env(safe-area-inset-top)-1rem)] flex-col rounded-t-2xl border bg-background p-4 pb-[calc(1rem+env(safe-area-inset-bottom))] shadow-xl sm:inset-auto sm:top-1/2 sm:left-1/2 sm:w-full sm:max-w-md sm:-translate-1/2 sm:rounded-2xl sm:p-6"
		>
			<div class="flex items-center justify-between gap-2">
				<DialogTitle class="text-section">{{ title }}</DialogTitle>
				<DialogClose
					:aria-label="m.common_close()"
					class="grid size-11 shrink-0 place-items-center rounded-full hover:bg-accent"
					><X class="size-5" aria-hidden="true"
				/></DialogClose>
			</div>
			<DialogDescription class="sr-only">{{ description }}</DialogDescription>
			<div class="mt-2 overflow-y-auto overscroll-contain"><slot /></div>
		</RekaDialogContent>
	</DialogPortal>
</template>
