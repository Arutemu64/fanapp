<script setup lang="ts">
import { LocateFixed } from '@lucide/vue';
import { useCssVar, useElementSize } from '@vueuse/core';
import { computed, onScopeDispose, useTemplateRef, watchEffect } from 'vue';

import type { ScheduleEventWithSubscription } from '#lib/types/schedule.js';

import { m } from '#lib/paraglide/messages.js';
import { formatEventNumber } from '#lib/utils/formatters.js';

const props = defineProps<{
	event: ScheduleEventWithSubscription;
}>();

const emit = defineEmits<{
	jump: [];
}>();

const eventNumber = computed(() => formatEventNumber(props.event.number));
const title = computed(() =>
	eventNumber.value === null ? props.event.title : `${eventNumber.value} · ${props.event.title}`
);

const bar = useTemplateRef('bar');
const titleViewport = useTemplateRef('titleViewport');
const titleTrack = useTemplateRef('titleTrack');

const { height: barHeight } = useElementSize(bar, undefined, { box: 'border-box' });
const { width: viewportWidth } = useElementSize(titleViewport);
const { width: trackWidth } = useElementSize(titleTrack);

const titleOverflow = computed(() => Math.max(0, trackWidth.value - viewportWidth.value));

const accessoryClearance = useCssVar('--bottom-accessory-clearance');
watchEffect(() => {
	accessoryClearance.value = barHeight.value ? `calc(${barHeight.value}px + 0.5rem)` : '0px';
});
onScopeDispose(() => {
	accessoryClearance.value = '0px';
});
</script>

<template>
	<div
		ref="bar"
		class="@container pointer-events-none fixed inset-x-0 bottom-[calc(var(--bottom-nav-clearance)+0.5rem)] z-30 bottom-nav-insets md:sticky md:inset-x-auto md:bottom-6 md:mt-auto md:px-0 lg:bottom-8"
	>
		<button
			type="button"
			:aria-label="m.schedule_jump_to_current({ title })"
			class="pointer-events-auto mx-auto flex min-h-12 w-full max-w-md items-center justify-start gap-2.5 rounded-full border bg-background/85 px-3.5 py-1.5 text-left shadow-lg shadow-black/5 backdrop-blur-lg hover:bg-accent md:min-h-14 md:max-w-lg md:px-5 reduced-transparency:bg-background"
			@click="emit('jump')"
		>
			<span class="relative size-2 shrink-0 rounded-full bg-success" aria-hidden="true">
				<span
					:key="event.id"
					data-live-pulse
					class="live-pulse absolute inset-0 rounded-full bg-success opacity-0"
				/>
			</span>

			<span class="flex min-w-0 flex-1 flex-col gap-0.5">
				<span
					ref="titleViewport"
					data-title-viewport
					:data-title-overflow="titleOverflow > 1 ? '' : undefined"
					class="title-viewport block text-sm leading-tight font-semibold text-foreground"
					:style="{ '--title-overflow': `${titleOverflow}px` }"
				>
					<span :key="title" ref="titleTrack" data-title-track class="title-track block">{{
						title
					}}</span>
				</span>
				<span class="text-xs leading-tight font-medium text-muted-foreground">
					{{ m.home_on_stage() }}
				</span>
			</span>

			<LocateFixed class="size-5 shrink-0 text-primary" aria-hidden="true" />
		</button>
	</div>
</template>

<style scoped>
.title-track {
	overflow-wrap: anywhere;
}

@media (prefers-reduced-motion: no-preference) {
	.live-pulse {
		animation: live-pulse 600ms ease-out;
	}

	@container (width >= 13em) {
		.title-viewport {
			overflow: hidden;
		}

		.title-track {
			width: max-content;
			white-space: nowrap;
		}

		.title-viewport[data-title-overflow] {
			mask-image: linear-gradient(to right, black calc(100% - 0.5rem), transparent);
		}

		.title-viewport[data-title-overflow] .title-track {
			animation: scroll-title 4.8s ease-in-out;
		}
	}
}

@keyframes live-pulse {
	from {
		scale: 1;
		opacity: 0.55;
	}

	to {
		scale: 2.5;
		opacity: 0;
	}
}

@keyframes scroll-title {
	0%,
	18% {
		translate: 0;
	}

	78%,
	100% {
		translate: calc(-1 * (var(--title-overflow) + 0.5rem));
	}
}
</style>
