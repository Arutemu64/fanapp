<script setup lang="ts">
import { nextTick } from 'vue';
import { toast } from 'vue-sonner';

import { m } from '#lib/paraglide/messages.js';

interface PagedResult {
	isFetchNextPageError: boolean;
	hasNextPage: boolean;
}

const {
	hasNextPage,
	isFetching,
	isFetchingNextPage,
	fetchNextPage,
	list,
	itemSelector = ':scope > *',
	errorMessage
} = defineProps<{
	hasNextPage: boolean;
	isFetching: boolean;
	isFetchingNextPage: boolean;
	fetchNextPage: () => Promise<PagedResult>;
	list: HTMLElement | null | undefined;
	itemSelector?: string;
	errorMessage: string;
}>();

function items(): HTMLElement[] {
	return Array.from(list?.querySelectorAll<HTMLElement>(itemSelector) ?? []);
}

async function loadMore() {
	const before = new Set(items());
	const result = await fetchNextPage();
	if (result.isFetchNextPageError) {
		toast.error(errorMessage);
		return;
	}

	await nextTick();
	const after = items();
	let target = after.find((item) => !before.has(item));
	if (!target && !result.hasNextPage) {
		target = after.at(-1);
	}
	if (!target) return;

	const focusable = 'a[href], button:not([disabled])';
	const control = target.matches(focusable) ? target : target.querySelector<HTMLElement>(focusable);
	if (control) {
		control.focus();
		return;
	}
	if (!target.hasAttribute('tabindex')) {
		target.tabIndex = -1;
	}
	target.focus();
}
</script>

<template>
	<div v-if="hasNextPage" class="mt-4 flex justify-center">
		<button
			type="button"
			class="secondary w-full sm:w-auto"
			:disabled="isFetching"
			@click="loadMore"
		>
			{{ isFetchingNextPage ? m.common_loading() : m.common_show_more() }}
		</button>
	</div>
</template>
